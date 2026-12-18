"""应用配置：全部来自环境变量或 .env 文件。"""

from functools import lru_cache
from typing import Literal

from pydantic import Field
from pydantic_settings import BaseSettings, SettingsConfigDict


class Settings(BaseSettings):
    """服务配置，环境变量名与字段名一致（大小写不敏感）。"""

    model_config = SettingsConfigDict(
        env_file=".env",
        env_file_encoding="utf-8",
        extra="ignore",
    )

    app_name: str = "fde-deploy-test"
    app_host: str = "0.0.0.0"
    app_port: int = Field(default=8000, ge=1, le=65535)

    milvus_uri: str = "http://localhost:19530"
    milvus_token: str = ""
    milvus_db_name: str = "default"
    milvus_timeout: float = Field(default=10.0, gt=0)

    embedding_provider: Literal["sentence_transformers", "hash"] = "sentence_transformers"
    embedding_model: str = "sentence-transformers/all-MiniLM-L6-v2"
    embedding_dim: int = Field(default=256, ge=8)

    ingest_parser: Literal["unstructured", "native"] = "unstructured"
    ingest_root: str = "."
    ingest_collection: str = "fde_documents"
    ingest_max_file_mb: int = Field(default=10, ge=1, le=1024)
    ingest_max_files: int = Field(default=1000, ge=1, le=100000)
    ingest_batch_size: int = Field(default=200, ge=1, le=2000)
    ingest_upload_max_mb: int = Field(default=200, ge=1, le=10240)
    ingest_extensions: str = ""


@lru_cache
def get_settings() -> Settings:
    return Settings()
