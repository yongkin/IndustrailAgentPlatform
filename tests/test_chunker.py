import sys

import pytest

from fde_app.chunker import (
    DEFAULT_EXTENSIONS,
    SourceFile,
    chunk_file,
    extract_text,
    iter_source_files,
    normalize_text,
    split_text,
)


def test_split_short_text():
    assert split_text("hello", chunk_size=100, overlap=10) == ["hello"]


def test_split_empty_text():
    assert split_text("   \n\n ", chunk_size=100, overlap=10) == []


def test_split_respects_chunk_size():
    text = "第一句话。第二句话！第三句话？" * 100

    chunks = split_text(text, chunk_size=100, overlap=20)

    assert chunks
    assert all(len(chunk) <= 100 for chunk in chunks)


def test_split_hard_cut_without_separators():
    text = "a" * 250

    chunks = split_text(text, chunk_size=100, overlap=10)

    assert all(len(chunk) <= 100 for chunk in chunks)
    assert len(chunks) >= 3


def test_split_invalid_params():
    with pytest.raises(ValueError):
        split_text("x", chunk_size=100, overlap=100)
    with pytest.raises(ValueError):
        split_text("x", chunk_size=0, overlap=0)


def test_normalize_text():
    assert normalize_text("\ufeffa\r\nb\rc") == "a\nb\nc"


def test_iter_source_files(tmp_path):
    (tmp_path / "a.txt").write_text("hello", encoding="utf-8")
    (tmp_path / "b.pdf").write_bytes(b"%PDF-fake")
    (tmp_path / ".hidden").write_text("x", encoding="utf-8")
    (tmp_path / "skip.exe").write_bytes(b"MZ")
    (tmp_path / "empty.txt").write_text("", encoding="utf-8")
    sub = tmp_path / "sub"
    sub.mkdir()
    (sub / "c.md").write_text("# title", encoding="utf-8")

    files = iter_source_files(
        tmp_path,
        recursive=True,
        extensions=DEFAULT_EXTENSIONS,
        max_file_mb=10,
        max_files=100,
    )

    assert {item.relative for item in files} == {"a.txt", "b.pdf", "sub/c.md"}

    non_recursive = iter_source_files(
        tmp_path,
        recursive=False,
        extensions=DEFAULT_EXTENSIONS,
        max_file_mb=10,
        max_files=100,
    )
    assert {item.relative for item in non_recursive} == {"a.txt", "b.pdf"}


def test_chunk_file_plain(tmp_path):
    path = tmp_path / "note.md"
    path.write_text("段落一。\n\n段落二。", encoding="utf-8")
    source = SourceFile(path=path, relative="note.md", size=path.stat().st_size)

    chunks = chunk_file(source, chunk_size=50, overlap=5)

    assert len(chunks) >= 1
    assert chunks[0].source == "note.md"
    assert [chunk.chunk_index for chunk in chunks] == list(range(len(chunks)))
    assert all(len(chunk.chunk_hash) == 64 for chunk in chunks)


def test_chunk_file_rejects_binary(tmp_path):
    path = tmp_path / "bad.txt"
    path.write_bytes(b"\xff\xfe\x00binary")
    source = SourceFile(path=path, relative="bad.txt", size=path.stat().st_size)

    with pytest.raises(ValueError):
        chunk_file(source)


def test_extract_docx(tmp_path):
    from docx import Document

    document = Document()
    document.add_paragraph("第一段内容")
    document.add_paragraph("第二段内容")
    path = tmp_path / "demo.docx"
    document.save(str(path))

    text = extract_text(path)

    assert "第一段内容" in text
    assert "第二段内容" in text


def test_extract_docx_native(tmp_path):
    from docx import Document

    document = Document()
    document.add_paragraph("原生解析内容")
    path = tmp_path / "native.docx"
    document.save(str(path))

    text = extract_text(path, parser="native")

    assert "原生解析内容" in text


def test_extract_text_native(tmp_path):
    path = tmp_path / "note.md"
    path.write_text("段落一。\n\n段落二。", encoding="utf-8")

    assert normalize_text(extract_text(path, parser="native")) == "段落一。\n\n段落二。"


def test_extract_text_unstructured_keeps_paragraphs(tmp_path):
    path = tmp_path / "note.md"
    path.write_text("# 部署标题\n\n段落一。\n\n段落二。", encoding="utf-8")

    text = extract_text(path)

    assert "部署标题" in text
    assert "段落一。" in text
    assert "段落二。" in text


def test_extract_text_rejects_unknown_parser(tmp_path):
    path = tmp_path / "a.txt"
    path.write_text("x", encoding="utf-8")

    with pytest.raises(ValueError):
        extract_text(path, parser="bogus")  # type: ignore[arg-type]


def test_missing_unstructured_reports_install_hint(tmp_path, monkeypatch):
    path = tmp_path / "a.txt"
    path.write_text("hello", encoding="utf-8")
    monkeypatch.setitem(sys.modules, "unstructured.partition.text", None)

    with pytest.raises(RuntimeError, match="INGEST_PARSER"):
        extract_text(path)


def _write_minimal_pdf(path, text):
    objs = {
        1: b"<< /Type /Catalog /Pages 2 0 R >>",
        2: b"<< /Type /Pages /Kids [5 0 R] /Count 1 >>",
        3: b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
    }
    content = f"BT /F1 14 Tf 20 100 Td ({text}) Tj ET".encode("latin-1")
    objs[4] = b"<< /Length %d >>\nstream\n" % len(content) + content + b"\nendstream"
    objs[5] = (
        b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 144] "
        b"/Contents 4 0 R /Resources << /Font << /F1 3 0 R >> >> >>"
    )
    out = bytearray(b"%PDF-1.4\n")
    offsets = {}
    for num in sorted(objs):
        offsets[num] = len(out)
        out += b"%d 0 obj\n" % num + objs[num] + b"\nendobj\n"
    xref_pos = len(out)
    size = max(objs) + 1
    out += b"xref\n0 %d\n" % size
    out += b"0000000000 65535 f \n"
    for num in range(1, size):
        out += b"%010d 00000 n \n" % offsets[num]
    trailer = b"trailer\n<< /Size %d /Root 1 0 R >>\nstartxref\n%d\n%%%%EOF\n"
    out += trailer % (size, xref_pos)
    path.write_bytes(bytes(out))


def test_extract_pdf_pdfminer(tmp_path):
    path = tmp_path / "demo.pdf"
    _write_minimal_pdf(path, "Hello FDE PDF")

    text = extract_text(path)

    assert "Hello FDE PDF" in text


def test_extract_pdf_native(tmp_path):
    path = tmp_path / "native.pdf"
    _write_minimal_pdf(path, "Hello FDE Native")

    text = extract_text(path, parser="native")

    assert "Hello FDE Native" in text
