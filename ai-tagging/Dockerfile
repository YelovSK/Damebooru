FROM python:3.11-slim-trixie

ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    AI_TAGGING_HOST=0.0.0.0 \
    AI_TAGGING_PORT=8000 \
    AI_TAGGING_MODEL_DIR=/models

WORKDIR /app

ARG INSTALL_OPENVINO_GPU_DEPS=false

# Trixie has no intel-opencl-icd package, so the driver comes from Intel's releases.
# Each runtime release needs the compiler version named in its release notes.
RUN set -e; \
    apt-get update; \
    apt-get install -y --no-install-recommends curl; \
    if [ "$INSTALL_OPENVINO_GPU_DEPS" = "true" ]; then \
        mkdir /tmp/intel-gpu; \
        cd /tmp/intel-gpu; \
        runtime=https://github.com/intel/compute-runtime/releases/download/26.44.40734.8; \
        compiler=https://github.com/intel/intel-graphics-compiler/releases/download/v2.43.9; \
        curl -fsSL --retry 3 -o igc-core.deb "$compiler/intel-igc-core-2_2.43.9%2B23453_amd64.deb"; \
        curl -fsSL --retry 3 -o igc-opencl.deb "$compiler/intel-igc-opencl-2_2.43.9%2B23453_amd64.deb"; \
        curl -fsSL --retry 3 -o opencl-icd.deb "$runtime/intel-opencl-icd_26.44.40734.8-0_amd64.deb"; \
        curl -fsSL --retry 3 -o gmmlib.deb "$runtime/libigdgmm12_22.10.2_amd64.deb"; \
        printf '%s  %s\n' \
            552916f771d8ec69a04e88f7c5a760f29c9cb2302dbf721ebde2144eae94817f igc-core.deb \
            aec09bf2e1f30f6bfb79597a42b3f7d9935c5835c5cfbf863f28ceff48fc88d6 igc-opencl.deb \
            9d54a23957cb695a9602d389e70d124b3734331a732e7e20074bb6894e221d22 opencl-icd.deb \
            053fceadb84a1d2f9a30a0d1bc9b16424b3f1a90cc49900fcd80aadcf25c8a4d gmmlib.deb \
            | sha256sum -c -; \
        apt-get install -y --no-install-recommends ./*.deb ocl-icd-libopencl1 clinfo; \
        ldconfig; \
        cd /; \
        rm -rf /tmp/intel-gpu; \
    fi; \
    rm -rf /var/lib/apt/lists/*

COPY requirements.txt .

ARG INFERENCE_PACKAGE=onnxruntime==1.20.1

RUN pip install --no-cache-dir -r requirements.txt \
    && pip install --no-cache-dir "${INFERENCE_PACKAGE}"

COPY app ./app
COPY README.md .

EXPOSE 8000

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD curl -fsS "http://127.0.0.1:${AI_TAGGING_PORT}/health" || exit 1

CMD ["python", "-m", "app.main"]
