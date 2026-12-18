"""命令行入口：不启动 HTTP 服务也能验证 Milvus 连通性与入库/检索。"""

from __future__ import annotations

import argparse
import json
import sys
from typing import Any

from .config import get_settings
from .ingest import IngestService
from .milvus_service import MilvusService


def _print(payload: dict[str, Any]) -> None:
    print(json.dumps(payload, indent=2, ensure_ascii=False))


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        prog="fde-milvus",
        description="FDE 部署自检工具：验证 Milvus 连通性、切片入库与检索",
    )
    sub = parser.add_subparsers(dest="command", required=True)
    sub.add_parser("check", help="验证 Milvus 连通性")
    smoke = sub.add_parser("smoke", help="建表->写入->检索->清理 冒烟测试")
    smoke.add_argument("--dimension", type=int, default=8, help="向量维度，默认 8")
    smoke.add_argument("--rows", type=int, default=10, help="写入条数，默认 10")

    ingest = sub.add_parser("ingest", help="切片文件夹并写入向量库")
    ingest.add_argument("path", help="待入库目录（需位于 INGEST_ROOT 之下）")
    ingest.add_argument("--collection", default=None, help="目标集合名")
    ingest.add_argument("--chunk-size", type=int, default=800, help="切片长度，默认 800")
    ingest.add_argument("--overlap", type=int, default=100, help="切片重叠，默认 100")
    ingest.add_argument("--mode", choices=["skip", "replace"], default="skip")
    ingest.add_argument("--no-recursive", action="store_true", help="不递归子目录")

    search = sub.add_parser("search", help="向量检索已入库内容")
    search.add_argument("query", help="查询文本")
    search.add_argument("--collection", default=None, help="目标集合名")
    search.add_argument("--top-k", type=int, default=5, help="返回条数，默认 5")

    sub.add_parser("serve", help="启动 HTTP 服务")

    args = parser.parse_args(argv)
    settings = get_settings()

    if args.command == "serve":
        import uvicorn

        uvicorn.run("fde_app.api:app", host=settings.app_host, port=settings.app_port)
        return 0

    milvus = MilvusService(settings)
    try:
        if args.command == "check":
            result = milvus.check()
        elif args.command == "smoke":
            result = milvus.smoke_test(dimension=args.dimension, rows=args.rows)
        elif args.command == "ingest":
            result = IngestService(settings, milvus).ingest_path(
                args.path,
                collection=args.collection,
                chunk_size=args.chunk_size,
                overlap=args.overlap,
                recursive=not args.no_recursive,
                mode=args.mode,
            )
        else:
            result = IngestService(settings, milvus).search(
                args.query,
                collection=args.collection,
                top_k=args.top_k,
            )
    except Exception as exc:  # noqa: BLE001 - CLI 层输出错误并非零退出
        _print({"ok": False, "error": str(exc), "error_type": type(exc).__name__})
        return 1
    _print(result)
    return 0


if __name__ == "__main__":
    sys.exit(main())
