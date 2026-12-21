# Production CPU-only image for PhoBERT Comment Moderation (no PyTorch, no Java, no embedded model weights)
FROM python:3.11-slim AS builder

WORKDIR /app

COPY pyproject.toml ./
COPY app/ ./app/
COPY src/ ./src/

RUN pip install --no-cache-dir --prefix=/install .

FROM python:3.11-slim AS runtime

WORKDIR /app

ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    MODEL_BUNDLE_DIR=/app/models/model_bundle \
    ORT_INTRA_OP_THREADS=2 \
    USE_GPU=false \
    WORKERS=1 \
    GUNICORN_TIMEOUT=60 \
    ENABLE_TEST_UI=false \
    ENABLE_DOCS=false \
    ALLOW_INSECURE_NO_AUTH=false \
    HF_HUB_OFFLINE=1 \
    TRANSFORMERS_OFFLINE=1

RUN groupadd --system app \
    && useradd --system --gid app --no-create-home appuser

COPY --from=builder /install /usr/local
COPY app/ ./app/
COPY src/ ./src/

RUN mkdir -p /app/models \
    && chown -R appuser:app /app

EXPOSE 8000

USER appuser

HEALTHCHECK --interval=15s --timeout=5s --start-period=45s --retries=3 \
    CMD ["python", "-c", "import urllib.request; urllib.request.urlopen('http://127.0.0.1:8000/ready', timeout=3)"]

CMD ["sh", "-c", "exec gunicorn src.serving.app:app -w ${WORKERS:-1} -k uvicorn.workers.UvicornWorker --bind 0.0.0.0:8000 --timeout ${GUNICORN_TIMEOUT:-60} --graceful-timeout 30 --access-logfile - --error-logfile -"]
