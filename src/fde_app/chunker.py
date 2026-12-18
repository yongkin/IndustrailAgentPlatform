"""文件扫描、文本提取（Unstructured 分区器 / 原生回退）与递归切片。"""

from __future__ import annotations

import hashlib
import importlib
import os
from dataclasses import dataclass
from pathlib import Path
from typing import Literal

TEXT_EXTENSIONS = frozenset(
    {
        ".txt",
        ".md",
        ".markdown",
        ".json",
        ".csv",
        ".log",
        ".yaml",
        ".yml",
        ".py",
        ".js",
        ".ts",
        ".html",
        ".htm",
        ".rst",
        ".toml",
        ".ini",
        ".sql",
    }
)
PDF_EXTENSIONS = frozenset({".pdf"})
DOCX_EXTENSIONS = frozenset({".docx"})
DEFAULT_EXTENSIONS = TEXT_EXTENSIONS | PDF_EXTENSIONS | DOCX_EXTENSIONS

# 中英文友好的分隔符优先级：段落 -> 行 -> 句 -> 分句 -> 词 -> 硬切
DEFAULT_SEPARATORS = ["\n\n", "\n", "。", "！", "？", "；", ". ", "! ", "? ", "; ", "，", ", ", " "]


@dataclass(frozen=True)
class SourceFile:
    """待入库的文件，relative 为相对根目录的 posix 风格路径。"""

    path: Path
    relative: str
    size: int


@dataclass(frozen=True)
class TextChunk:
    """一个切片及其溯源信息。"""

    text: str
    source: str
    chunk_index: int
    chunk_hash: str


def iter_source_files(
    root: Path,
    *,
    recursive: bool = True,
    extensions: frozenset[str] = DEFAULT_EXTENSIONS,
    max_file_mb: int = 10,
    max_files: int = 1000,
) -> list[SourceFile]:
    """扫描目录下可入库的文件，跳过隐藏项、空文件与超限文件。"""
    candidates = root.rglob("*") if recursive else root.glob("*")
    max_bytes = max_file_mb * 1024 * 1024
    files: list[SourceFile] = []

    for path in sorted(candidates):
        if len(files) >= max_files:
            break
        if not path.is_file():
            continue
        relative = path.relative_to(root)
        if any(part.startswith(".") for part in relative.parts):
            continue
        if path.suffix.lower() not in extensions:
            continue
        size = path.stat().st_size
        if size == 0 or size > max_bytes:
            continue
        files.append(SourceFile(path=path, relative=relative.as_posix(), size=size))
    return files


ParserName = Literal["unstructured", "native"]

# unstructured 的文本分类依赖 spaCy 模型，缺失时默认会联网安装并长时间阻塞；
# 这里关闭运行时安装，让模型缺失时快速失败并给出明确报错。
os.environ.setdefault("UNSTRUCTURED_SPACY_AUTO_INSTALL", "false")
os.environ.setdefault("UNSTRUCTURED_DISABLE_NOTICE", "1")


def extract_text(path: Path, *, parser: ParserName = "unstructured") -> str:
    """按扩展名提取文本；解码/解析失败抛出 ValueError。"""
    if parser == "native":
        return _extract_native(path)
    if parser != "unstructured":
        raise ValueError(f"不支持的解析器: {parser}")
    suffix = path.suffix.lower()
    if suffix in PDF_EXTENSIONS:
        # unstructured 的 PDF fast 策略与 pdfminer.six 同引擎；其 partition_pdf
        # 顶层依赖 torch 推理栈，这里直接复用同款引擎，避免引入 GB 级依赖。
        return _extract_pdf_pdfminer(path)
    if suffix in DOCX_EXTENSIONS:
        return _extract_docx_unstructured(path)
    return _extract_text_unstructured(path)


def chunk_file(
    source: SourceFile,
    chunk_size: int = 800,
    overlap: int = 100,
    *,
    parser: ParserName = "unstructured",
) -> list[TextChunk]:
    """读取并切片单个文件，返回携带源路径与序号的切片列表。"""
    text = extract_text(source.path, parser=parser)
    pieces = split_text(text, chunk_size=chunk_size, overlap=overlap)
    return [
        TextChunk(
            text=piece,
            source=source.relative,
            chunk_index=index,
            chunk_hash=hashlib.sha256(piece.encode("utf-8")).hexdigest(),
        )
        for index, piece in enumerate(pieces)
        if piece.strip()
    ]


def normalize_text(text: str) -> str:
    """统一换行符并去除 BOM。"""
    text = text.lstrip("\ufeff")
    return text.replace("\r\n", "\n").replace("\r", "\n")


def split_text(
    text: str,
    chunk_size: int = 800,
    overlap: int = 100,
    separators: list[str] | None = None,
) -> list[str]:
    """递归分隔符切分 + 相邻块重叠，保证每块长度不超过 chunk_size。"""
    if chunk_size <= 0:
        raise ValueError("chunk_size 必须大于 0")
    if overlap < 0 or overlap >= chunk_size:
        raise ValueError("overlap 必须满足 0 <= overlap < chunk_size")

    text = normalize_text(text)
    if not text.strip():
        return []
    if len(text) <= chunk_size:
        return [text.strip()]

    pieces = _split_recursive(text, chunk_size, separators or DEFAULT_SEPARATORS)
    return _merge_pieces(pieces, chunk_size, overlap)


def _split_recursive(text: str, chunk_size: int, separators: list[str]) -> list[str]:
    """用第一个分隔符切段；超长段用后续分隔符递归处理，兜底硬切。"""
    if len(text) <= chunk_size:
        return [text]

    separator = separators[0] if separators else ""
    if separator == "":
        return [text[start : start + chunk_size] for start in range(0, len(text), chunk_size)]

    remaining = separators[1:]
    raw_parts = text.split(separator)
    parts: list[str] = []
    for index, part in enumerate(raw_parts):
        is_last = index == len(raw_parts) - 1
        piece = part if is_last else part + separator  # 保留分隔符，避免句子粘连
        if not piece:
            continue
        if len(piece) <= chunk_size:
            parts.append(piece)
        else:
            parts.extend(_split_recursive(piece, chunk_size, remaining))
    return parts


def _merge_pieces(pieces: list[str], chunk_size: int, overlap: int) -> list[str]:
    """贪心合并语义段，必要时携带上一块尾部 overlap 个字符。"""
    chunks: list[str] = []
    current = ""
    for piece in pieces:
        if len(current) + len(piece) <= chunk_size:
            current += piece
            continue
        if current.strip():
            chunks.append(current.strip())
        tail = current[-overlap:] if overlap > 0 and current.strip() else ""
        candidate = tail + piece
        current = candidate if len(candidate) <= chunk_size else piece
    if current.strip():
        chunks.append(current.strip())
    return chunks


def _extract_native(path: Path) -> str:
    """原生解析器：pypdf / python-docx / 严格 UTF-8 解码。"""
    suffix = path.suffix.lower()
    if suffix in PDF_EXTENSIONS:
        return _extract_pdf(path)
    if suffix in DOCX_EXTENSIONS:
        return _extract_docx(path)
    return _extract_plain(path)


def _load_partitioner(module_path: str):
    """惰性导入 unstructured 分区器，缺失时给出可操作的报错。"""
    try:
        return importlib.import_module(module_path)
    except ImportError as exc:
        raise RuntimeError(
            "缺少 unstructured 解析依赖，请执行 pip install -e . 安装，"
            "或将 INGEST_PARSER 设置为 native 使用内置解析器"
        ) from exc


def _extract_text_unstructured(path: Path) -> str:
    text = _extract_plain(path)
    module = _load_partitioner("unstructured.partition.text")
    return _join_elements(module.partition_text(text=text))


def _extract_docx_unstructured(path: Path) -> str:
    module = _load_partitioner("unstructured.partition.docx")
    try:
        elements = module.partition_docx(filename=str(path))
    except Exception as exc:  # noqa: BLE001 - 统一转为可读的解析错误
        raise ValueError(f"DOCX 解析失败: {exc}") from exc
    return _join_elements(elements)


def _extract_pdf_pdfminer(path: Path) -> str:
    """与 unstructured PDF fast 策略相同的 pdfminer.six 引擎。"""
    from pdfminer.high_level import extract_text as pdfminer_extract_text
    from pdfminer.pdfdocument import PDFPasswordIncorrect
    from pdfminer.pdfparser import PDFSyntaxError

    try:
        text = pdfminer_extract_text(str(path))
    except PDFPasswordIncorrect as exc:
        raise ValueError("PDF 已加密，无法提取文本") from exc
    except PDFSyntaxError as exc:
        raise ValueError(f"PDF 解析失败: {exc}") from exc
    return text.strip()


def _join_elements(elements) -> str:
    parts = [str(element).strip() for element in elements]
    return "\n\n".join(part for part in parts if part)


def _extract_plain(path: Path) -> str:
    data = path.read_bytes()
    try:
        return data.decode("utf-8")
    except UnicodeDecodeError as exc:
        raise ValueError("文件不是有效的 UTF-8 文本，已跳过") from exc


def _extract_pdf(path: Path) -> str:
    from pypdf import PdfReader

    reader = PdfReader(str(path))
    if reader.is_encrypted:
        raise ValueError("PDF 已加密，无法提取文本")
    pages = [(page.extract_text() or "").strip() for page in reader.pages]
    return "\n\n".join(page for page in pages if page)


def _extract_docx(path: Path) -> str:
    from docx import Document

    document = Document(str(path))
    parts = [paragraph.text.strip() for paragraph in document.paragraphs if paragraph.text.strip()]
    for table in document.tables:
        for row in table.rows:
            cells = [cell.text.strip() for cell in row.cells if cell.text.strip()]
            if cells:
                parts.append(" | ".join(cells))
    return "\n".join(parts)
