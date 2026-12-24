from __future__ import annotations

import json
import sys
import threading
import time
from collections.abc import Callable, Sequence
from dataclasses import dataclass
from pathlib import Path

import numpy as np
import requests
from huggingface_hub import hf_hub_url
from PIL import Image, UnidentifiedImageError

from .int8_weights import convert_to_int8_weights
from .models import ModelSpec, TagList
from .schemas import TagResult
from .settings import Settings

CATEGORY_ORDER = ["copyright", "character", "artist", "general", "style", "meta", "rating", "year"]
WHITE = (255, 255, 255)


class TaggingError(Exception):
    pass


@dataclass(frozen=True)
class RawTaggingResult:
    rating: str | None
    tags: list[TagResult]
    tags_by_category: dict[str, list[TagResult]]
    preprocess_ms: float
    inference_ms: float


Infer = Callable[[np.ndarray], Sequence[np.ndarray]]


class Tagger:
    def __init__(self, spec: ModelSpec, infer: Infer, active_provider: str, tags: TagList) -> None:
        self.spec = spec
        self.infer = infer
        self.active_provider = active_provider
        self.tags = tags
        present = {category for _, category in tags}
        self.categories = [
            *[category for category in CATEGORY_ORDER if category in present],
            *sorted(present.difference(CATEGORY_ORDER)),
        ]
        category_codes = {category: code for code, category in enumerate(self.categories)}
        self.category_codes = np.array([category_codes[category] for _, category in tags])
        self.category_thresholds = np.array([spec.threshold_for(category) for category in self.categories])
        rating_tags = [(idx, spec.rating_tags[name]) for idx, (name, _) in enumerate(tags) if name in spec.rating_tags]
        self.rating_indices = np.array([idx for idx, _ in rating_tags], dtype=np.int64)
        self.rating_names = [rating for _, rating in rating_tags]
        self.is_rating = np.zeros(len(tags), dtype=bool)
        self.is_rating[self.rating_indices] = True
        # Requests run in parallel threads, but inference must not: OpenVINO's compiled model
        # fails with "Infer Request is busy", and ONNX Runtime's CUDA provider can hit
        # "illegal memory access" with FP16 models, which breaks the session for good.
        # The device runs one image at a time anyway, so serializing costs nothing.
        self._infer_lock = threading.Lock()

    @classmethod
    def load(cls, spec: ModelSpec, settings: Settings) -> "Tagger":
        try:
            model_dir = settings.model_dir / (spec.files_id or spec.id)
            model_dir.mkdir(parents=True, exist_ok=True)
            model_path = prepare_model_file(spec, model_dir)
            tags_path = download_file_with_progress(
                repo_id=spec.repo,
                filename=spec.tags_file,
                destination=model_dir / spec.tags_file,
            )

            with Path(tags_path).open("r", encoding="utf-8") as tags_file:
                tags = spec.read_tags(json.load(tags_file))

            if settings.provider == "openvino":
                infer, active_provider = load_openvino(model_path, settings)
            else:
                infer, active_provider = load_onnxruntime(model_path, settings)

            return cls(spec=spec, infer=infer, active_provider=active_provider, tags=tags)
        except Exception as ex:
            raise TaggingError(f"Failed to load {spec.id}: {ex}") from ex

    def tag_path(
        self,
        image_path: Path,
        *,
        threshold: float | None,
        min_confidence: float,
        top_k: int,
        include_below_threshold: bool,
        replace_underscores: bool,
    ) -> RawTaggingResult:
        try:
            started_at = time.perf_counter()
            image_array = self._preprocess(image_path)
            preprocess_ms = elapsed_ms_since(started_at)
            with self._infer_lock:
                started_at = time.perf_counter()
                outputs = self.infer(image_array[np.newaxis, :])
                inference_ms = elapsed_ms_since(started_at)
        except UnidentifiedImageError as ex:
            raise TaggingError("Uploaded file is not a readable image.") from ex
        except Exception as ex:
            raise TaggingError(f"Inference failed: {ex}") from ex

        output = outputs[self.spec.output_index]
        probabilities = (output if self.spec.outputs_probabilities else sigmoid(output))[0]

        # The ratings are mutually exclusive classes, so the likeliest one is the rating whatever its score.
        rating = (
            self.rating_names[int(np.argmax(probabilities[self.rating_indices]))]
            if self.rating_indices.size
            else None
        )

        candidates = np.flatnonzero((probabilities >= min_confidence) & ~self.is_rating)
        if not include_below_threshold:
            thresholds = (
                self.category_thresholds[self.category_codes[candidates]]
                if threshold is None
                else threshold
            )
            candidates = candidates[probabilities[candidates] >= thresholds]
        candidates = candidates[np.argsort(-probabilities[candidates], kind="stable")]
        candidate_codes = self.category_codes[candidates]

        tags_by_category: dict[str, list[TagResult]] = {}
        for code, category in enumerate(self.categories):
            indices = candidates[candidate_codes == code][:top_k]
            if indices.size:
                tags_by_category[category] = [
                    TagResult(
                        name=self.tags[idx][0].replace("_", " ") if replace_underscores else self.tags[idx][0],
                        score=round(float(probabilities[idx]), 6),
                        category=category,
                    )
                    for idx in indices
                ]

        flat_tags = sorted(
            (tag for tags in tags_by_category.values() for tag in tags),
            key=lambda tag: tag.score,
            reverse=True,
        )

        return RawTaggingResult(
            rating=rating,
            tags=flat_tags,
            tags_by_category=tags_by_category,
            preprocess_ms=preprocess_ms,
            inference_ms=inference_ms,
        )

    def _preprocess(self, image_path: Path) -> np.ndarray:
        spec = self.spec
        with Image.open(image_path) as image:
            width, height = image.size
            if width <= 0 or height <= 0:
                raise TaggingError("Image has invalid dimensions.")

            if image.mode in ("RGBA", "LA", "PA") or "transparency" in image.info:
                rgba = image.convert("RGBA")
                image = Image.new("RGB", rgba.size, WHITE)
                image.paste(rgba, mask=rgba.getchannel("A"))
            else:
                image = image.convert("RGB")

            scale = spec.image_size / max(width, height)
            new_width = max(1, round(width * scale))
            new_height = max(1, round(height * scale))

            resized = image.resize((new_width, new_height), spec.resample)
            padded = Image.new("RGB", (spec.image_size, spec.image_size), spec.pad_color)
            padded.paste(
                resized,
                ((spec.image_size - new_width) // 2, (spec.image_size - new_height) // 2),
            )

            image_array = np.asarray(padded, dtype=np.float32) / 255.0
            image_array = (image_array - np.array(spec.mean, dtype=np.float32)) / np.array(spec.std, dtype=np.float32)
            return np.transpose(image_array, (2, 0, 1)).astype(np.float32)


def prepare_model_file(spec: ModelSpec, model_dir: Path) -> Path:
    int8_path = (model_dir / spec.model_file).with_suffix(".int8.xml")
    if spec.int8_weights and int8_path.exists():
        return int8_path

    model_path = download_file_with_progress(
        repo_id=spec.repo,
        filename=spec.model_file,
        destination=model_dir / spec.model_file,
    )
    if not spec.int8_weights:
        return model_path

    print(f"Converting {spec.model_file} to 8-bit weights...", file=sys.stderr, flush=True)
    convert_to_int8_weights(model_path, int8_path, spec.image_size)
    return int8_path


def load_onnxruntime(model_path: Path, settings: Settings) -> tuple[Infer, str]:
    import onnxruntime as ort

    print("Available ONNX Runtime providers:", ort.get_available_providers(), file=sys.stderr)
    print("Requested ONNX Runtime providers:", settings.onnx_providers, file=sys.stderr)

    if settings.provider == "cuda":
        # Makes CUDA/cuDNN from the nvidia-* pip packages loadable; without this ONNX
        # Runtime silently falls back to the CPU when no system-wide CUDA is installed.
        ort.preload_dlls()

    session = ort.InferenceSession(model_path, providers=settings.onnx_providers)
    input_name = session.get_inputs()[0].name

    print("Active ONNX Runtime providers:", session.get_providers(), file=sys.stderr)

    return (
        lambda image_batch: session.run(None, {input_name: image_batch}),
        session.get_providers()[0],
    )


def load_openvino(model_path: Path, settings: Settings) -> tuple[Infer, str]:
    import openvino as ov

    core = ov.Core()
    if settings.openvino_cache_dir:
        Path(settings.openvino_cache_dir).mkdir(parents=True, exist_ok=True)
        core.set_property({"CACHE_DIR": settings.openvino_cache_dir})

    # Compiling from the path, not from a read_model() result, lets OpenVINO import a
    # cached blob without parsing the ONNX file, which would briefly hold several
    # copies of the weights.
    compiled_model = core.compile_model(
        model_path,
        settings.openvino_device,
        {"PERFORMANCE_HINT": "LATENCY"},
    )

    print("OpenVINO device:", settings.openvino_device, file=sys.stderr)

    return (
        lambda image_batch: compiled_model(image_batch).to_tuple(),
        f"OpenVINO:{settings.openvino_device}",
    )


def elapsed_ms_since(started_at: float) -> float:
    return round((time.perf_counter() - started_at) * 1000, 2)


def sigmoid(values: np.ndarray) -> np.ndarray:
    return 1.0 / (1.0 + np.exp(-values))


def download_file_with_progress(repo_id: str, filename: str, destination: Path) -> Path:
    if destination.exists() and destination.stat().st_size > 0:
        print(f"Using cached {filename}: {destination}", file=sys.stderr, flush=True)
        return destination

    url = hf_hub_url(repo_id=repo_id, filename=filename)
    temp_destination = destination.with_suffix(destination.suffix + ".partial")
    temp_destination.unlink(missing_ok=True)

    print(f"Downloading {repo_id}/{filename}...", file=sys.stderr, flush=True)
    with requests.get(url, stream=True, timeout=(10, 60)) as response:
        response.raise_for_status()
        total_bytes = int(response.headers.get("content-length") or 0)
        downloaded_bytes = 0
        last_report_at = time.monotonic()

        with temp_destination.open("wb") as output:
            for chunk in response.iter_content(chunk_size=1024 * 1024):
                if not chunk:
                    continue
                output.write(chunk)
                downloaded_bytes += len(chunk)

                now = time.monotonic()
                if now - last_report_at >= 2:
                    print_download_progress(filename, downloaded_bytes, total_bytes)
                    last_report_at = now

    temp_destination.replace(destination)
    print_download_progress(filename, destination.stat().st_size, destination.stat().st_size)
    print(f"Downloaded {filename} to {destination}", file=sys.stderr, flush=True)
    return destination


def print_download_progress(filename: str, downloaded_bytes: int, total_bytes: int) -> None:
    if total_bytes > 0:
        percent = downloaded_bytes / total_bytes * 100
        print(
            f"{filename}: {format_mib(downloaded_bytes)} / {format_mib(total_bytes)} ({percent:.1f}%)",
            file=sys.stderr,
            flush=True,
        )
    else:
        print(f"{filename}: {format_mib(downloaded_bytes)} downloaded", file=sys.stderr, flush=True)


def format_mib(byte_count: int) -> str:
    return f"{byte_count / 1024 / 1024:.1f} MiB"
