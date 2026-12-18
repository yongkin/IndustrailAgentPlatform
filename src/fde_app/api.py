"""FastAPI 应用：部署健康检查、Milvus 连接测试与切片入库/检索接口。"""

from __future__ import annotations

import contextlib
import shutil
from datetime import datetime, timezone
from pathlib import Path, PurePosixPath
from typing import Any, Literal
from uuid import uuid4

from fastapi import FastAPI, File, Form, HTTPException, Query, UploadFile
from fastapi.concurrency import run_in_threadpool
from fastapi.responses import FileResponse
from pydantic import BaseModel, Field

from . import __version__
from .config import get_settings
from .ingest import IngestService
from .milvus_service import MilvusService

settings = get_settings()
milvus = MilvusService(settings)

ingest_service: IngestService | None = None

# 上传暂存目录固定在 INGEST_ROOT 之下，入库完成后清理
STAGING_DIR_NAME = "_uploads"
UPLOAD_CHUNK_SIZE = 1024 * 1024
STATIC_DIR = Path(__file__).resolve().parent / "static"


class IngestRequest(BaseModel):
    """文件夹切片入库参数。"""

    path: str = Field(min_length=1, description="待入库目录（需位于 INGEST_ROOT 之下）")
    collection: str | None = Field(default=None, description="目标集合，默认 INGEST_COLLECTION")
    chunk_size: int = Field(default=800, ge=100, le=8000)
    overlap: int = Field(default=100, ge=0, le=4000)
    recursive: bool = True
    mode: Literal["skip", "replace"] = "skip"


class SearchRequest(BaseModel):
    """向量检索参数。"""

    query: str = Field(min_length=1)
    collection: str | None = Field(default=None, description="目标集合，默认 INGEST_COLLECTION")
    top_k: int = Field(default=5, ge=1, le=50)


def get_ingest_service() -> IngestService:
    """惰性构建：Embedder（模型加载）开销大，不随服务启动初始化。"""
    global ingest_service
    if ingest_service is None:
        ingest_service = IngestService(settings, milvus)
    return ingest_service


app = FastAPI(
    title="FDE Deploy Test",
    description="FDE 部署验证服务：健康检查、Milvus 连接测试、文件夹切片入库与检索",
    version=__version__,
)


def _service_unavailable(exc: Exception) -> HTTPException:
    return HTTPException(
        status_code=503,
        detail={"ok": False, "error": str(exc), "error_type": type(exc).__name__},
    )


def _map_error(exc: Exception) -> HTTPException:
    """按异常类型映射 HTTP 状态码：403/404/400，其余归为依赖不可用 503。"""
    if isinstance(exc, PermissionError):
        status_code = 403
    elif isinstance(exc, FileNotFoundError):
        status_code = 404
    elif isinstance(exc, ValueError):
        status_code = 400
    else:
        status_code = 503
    return HTTPException(
        status_code=status_code,
        detail={"ok": False, "error": str(exc), "error_type": type(exc).__name__},
    )


@app.get("/", tags=["meta"])
def root() -> dict[str, Any]:
    return {
        "app": settings.app_name,
        "version": __version__,
        "docs": "/docs",
        "endpoints": [
            "/health",
            "/health/milvus",
            "/collections",
            "/smoke-test",
            "/ingest",
            "/ingest/upload",
            "/search",
            "/ui",
        ],
    }


@app.get("/health", tags=["health"])
def health() -> dict[str, Any]:
    """进程存活探针，不依赖外部组件。"""
    return {
        "status": "ok",
        "app": settings.app_name,
        "version": __version__,
        "time": datetime.now(timezone.utc).isoformat(),
    }


@app.get("/health/milvus", tags=["health"])
def milvus_health() -> dict[str, Any]:
    """Milvus 连通性探针，失败时返回 503。"""
    try:
        return milvus.check()
    except Exception as exc:  # noqa: BLE001 - 统一转换为 503
        raise _service_unavailable(exc) from exc


@app.get("/collections", tags=["milvus"])
def list_collections() -> dict[str, Any]:
    """列出当前数据库下的集合。"""
    try:
        names = milvus.list_collections()
    except Exception as exc:  # noqa: BLE001
        raise _service_unavailable(exc) from exc
    return {"count": len(names), "collections": names}


@app.post("/smoke-test", tags=["milvus"])
def smoke_test(
    dimension: int = Query(default=8, ge=2, le=1024),
    rows: int = Query(default=10, ge=1, le=1000),
) -> dict[str, Any]:
    """完整读写链路测试：建表、写入、检索、清理。"""
    try:
        return milvus.smoke_test(dimension=dimension, rows=rows)
    except Exception as exc:  # noqa: BLE001
        raise _service_unavailable(exc) from exc


@app.post("/ingest", tags=["ingest"])
def ingest(request: IngestRequest) -> dict[str, Any]:
    """扫描文件夹、切片、向量化并写入 Milvus（单文件失败不中断）。"""
    try:
        return get_ingest_service().ingest_path(
            request.path,
            collection=request.collection,
            chunk_size=request.chunk_size,
            overlap=request.overlap,
            recursive=request.recursive,
            mode=request.mode,
        )
    except Exception as exc:  # noqa: BLE001
        raise _map_error(exc) from exc


@app.post("/search", tags=["ingest"])
def search(request: SearchRequest) -> dict[str, Any]:
    """用同一 Embedder 编码查询，在已入库集合中检索。"""
    try:
        return get_ingest_service().search(
            request.query,
            collection=request.collection,
            top_k=request.top_k,
        )
    except Exception as exc:  # noqa: BLE001
        raise _map_error(exc) from exc


def _safe_relative_path(filename: str | None) -> PurePosixPath:
    """校验上传文件相对路径，拒绝绝对路径、盘符与越界片段。"""
    raw = (filename or "").replace("\\", "/").strip()
    relative = PurePosixPath(raw)
    invalid = (
        not raw
        or relative.is_absolute()
        or any(part in {"", ".", ".."} or ":" in part for part in relative.parts)
    )
    if invalid:
        raise HTTPException(
            status_code=400,
            detail={"ok": False, "error": f"非法文件名: {filename}", "error_type": "ValueError"},
        )
    return relative


@app.post("/ingest/upload", tags=["ingest"])
async def ingest_upload(
    files: list[UploadFile] = File(..., description="待入库文件，filename 需携带相对路径"),
    collection: str | None = Form(default=None),
    mode: Literal["skip", "replace"] = Form(default="skip"),
    chunk_size: int = Form(default=800, ge=100, le=8000),
    overlap: int = Form(default=100, ge=0, le=4000),
) -> dict[str, Any]:
    """接收浏览器上传的文件夹内容，暂存后入库，完成后删除暂存目录。"""
    if not files:
        raise HTTPException(
            status_code=400,
            detail={"ok": False, "error": "未收到任何文件", "error_type": "ValueError"},
        )
    if len(files) > settings.ingest_max_files:
        raise HTTPException(
            status_code=400,
            detail={
                "ok": False,
                "error": f"文件数超过上限 {settings.ingest_max_files}",
                "error_type": "ValueError",
            },
        )

    root = Path(settings.ingest_root).resolve()
    batch_name = f"{datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S')}-{uuid4().hex[:8]}"
    batch_dir = root / STAGING_DIR_NAME / batch_name
    max_bytes = settings.ingest_upload_max_mb * 1024 * 1024
    received = 0
    total_bytes = 0

    try:
        for upload in files:
            relative = _safe_relative_path(upload.filename)
            destination = batch_dir / relative
            destination.parent.mkdir(parents=True, exist_ok=True)
            with destination.open("wb") as output:
                while chunk := await upload.read(UPLOAD_CHUNK_SIZE):
                    total_bytes += len(chunk)
                    if total_bytes > max_bytes:
                        raise HTTPException(
                            status_code=413,
                            detail={
                                "ok": False,
                                "error": f"上传总大小超过 {settings.ingest_upload_max_mb} MB",
                                "error_type": "ValueError",
                            },
                        )
                    output.write(chunk)
            received += 1

        result = await run_in_threadpool(
            get_ingest_service().ingest_path,
            str(batch_dir),
            collection=collection,
            chunk_size=chunk_size,
            overlap=overlap,
            recursive=True,
            mode=mode,
        )
        result["upload"] = {
            "batch": batch_name,
            "files_received": received,
            "bytes_received": total_bytes,
        }
        return result
    except HTTPException:
        raise
    except Exception as exc:  # noqa: BLE001
        raise _map_error(exc) from exc
    finally:
        shutil.rmtree(batch_dir, ignore_errors=True)
        with contextlib.suppress(OSError):
            (root / STAGING_DIR_NAME).rmdir()


@app.get("/ui", include_in_schema=False)
def ui() -> FileResponse:
    """内置网页工作台：选择本地文件夹上传入库，并可检索 Milvus。"""
    index = STATIC_DIR / "index.html"
    if not index.is_file():
        raise HTTPException(status_code=404, detail="前端资源缺失")
    return FileResponse(index, media_type="text/html; charset=utf-8")
