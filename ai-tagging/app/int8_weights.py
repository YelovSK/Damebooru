from __future__ import annotations

from pathlib import Path

import numpy as np

# Smaller weights aren't worth the extra scale and zero point.
MIN_WEIGHT_COUNT = 64 * 1024


def convert_to_int8_weights(source: Path, destination: Path, image_size: int) -> None:
    """Writes a copy of an ONNX model as OpenVINO IR with its MatMul weights stored in 8 bits.

    Only storage changes: each output channel gets its own scale and zero point, and the device
    turns the weights back into floats, so no calibration images are needed.
    """
    import openvino as ov

    model = ov.Core().read_model(source)
    # Fixing the shape before saving folds the position embedding math into constants,
    # which takes noticeably less memory at runtime.
    model.reshape([1, 3, image_size, image_size])

    for node in model.get_ops():
        if node.get_type_name() != "MatMul":
            continue

        weight = node.input_value(1).get_node()
        if (
            weight.get_type_name() != "Constant"
            or len(weight.shape) != 2
            or weight.get_element_type() != ov.Type.f32
            or np.prod(weight.shape) < MIN_WEIGHT_COUNT
        ):
            continue

        input_axis = 1 if node.get_attributes()["transpose_b"] else 0
        node.input(1).replace_source_output(compress(weight.data, input_axis).output(0))

    # The .xml is what marks the conversion as finished, so it has to appear last.
    temp_xml = destination.with_name(f"partial-{destination.name}")
    temp_bin = temp_xml.with_suffix(".bin")
    ov.save_model(model, temp_xml, compress_to_fp16=True)
    temp_bin.replace(destination.with_suffix(".bin"))
    temp_xml.replace(destination)


def compress(weight: np.ndarray, input_axis: int):
    import openvino as ov
    from openvino import opset13 as ops

    # Zero has to stay inside the range, so that it's stored exactly.
    low = np.minimum(weight.min(axis=input_axis, keepdims=True), 0)
    high = np.maximum(weight.max(axis=input_axis, keepdims=True), 0)
    scale = np.maximum((high - low) / 255, np.finfo(np.float16).tiny).astype(np.float32)
    zero_point = np.clip(np.round(-low / scale), 0, 255).astype(np.uint8)
    # In place, because the largest layer takes about 450 MB per copy.
    levels = weight / scale
    np.round(levels, out=levels)
    levels += zero_point
    quantized = np.clip(levels, 0, 255, out=levels).astype(np.uint8)

    # OpenVINO recognizes exactly this shape of graph as compressed weights.
    centered = ops.subtract(
        ops.convert(ops.constant(quantized), ov.Type.f16),
        ops.convert(ops.constant(zero_point), ov.Type.f16),
    )
    scaled = ops.multiply(centered, ops.constant(scale.astype(np.float16)))
    return ops.convert(scaled, ov.Type.f32)
