FROM python:3.12-slim

ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    PIP_NO_CACHE_DIR=1

WORKDIR /app

COPY pyproject.toml README.md ./
COPY src ./src
# INSTALL_ML=true 时额外安装 sentence-transformers（依赖 torch，镜像体积大，按需开启）
# PIP_INDEX_URL 可指定国内 pip 镜像加速构建，默认使用官方源
ARG INSTALL_ML=false
ARG PIP_INDEX_URL=""
RUN set -eux; \
    if [ -n "$PIP_INDEX_URL" ]; then export PIP_ARGS="--index-url $PIP_INDEX_URL"; fi; \
    pip install --no-cache-dir --timeout 60 --retries 5 ${PIP_ARGS:-} .; \
    if [ "$INSTALL_ML" = "true" ]; then \
        pip install --no-cache-dir --timeout 60 --retries 5 ${PIP_ARGS:-} ".[ml]"; \
    fi

RUN useradd --create-home --uid 1000 appuser
USER appuser

EXPOSE 8000

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD python -c "import urllib.request; urllib.request.urlopen('http://127.0.0.1:8000/health', timeout=3)"

CMD ["uvicorn", "fde_app.api:app", "--host", "0.0.0.0", "--port", "8000"]
