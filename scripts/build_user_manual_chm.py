# -*- coding: utf-8 -*-
"""Build OpenStrata2D bilingual CHM manuals from existing HTML + screenshot assets.

Requires HTML Help Workshop compiler (hhc.exe).
Set HHC_EXE to the compiler path, or install HTML Help Workshop so hhc.exe is on PATH.
"""
from __future__ import annotations

import html as html_lib
import os
import re
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DOCS = ROOT / "docs"
BUILD = DOCS / "_chm_build"
DEFAULT_HHC_CANDIDATES = [
    Path(os.environ["HHC_EXE"]) if os.environ.get("HHC_EXE") else None,
    Path(r"C:\\Program Files (x86)\\HTML Help Workshop\\hhc.exe"),
    Path(r"C:\\Program Files\\HTML Help Workshop\\hhc.exe"),
]

CSS = """
body { font-family: "Microsoft YaHei", "Segoe UI", sans-serif; font-size: 11pt; line-height: 1.45; color: #222; margin: 12px 16px; }
h1 { font-size: 18pt; border-bottom: 2px solid #1a5fb4; padding-bottom: 6px; }
h2 { font-size: 14pt; color: #1a5fb4; margin-top: 1.2em; }
h3 { font-size: 12pt; margin-top: 1em; }
figure { margin: 10px auto; text-align: center; }
img { max-width: 98%; height: auto; border: 1px solid #ccc; }
figcaption { font-size: 9pt; color: #555; margin-top: 4px; }
table { border-collapse: collapse; width: 100%; margin: 8px 0 12px; font-size: 10pt; }
th, td { border: 1px solid #bbb; padding: 4px 8px; vertical-align: top; }
th { background: #e8f0fe; }
code, pre { font-family: Consolas, "Courier New", monospace; font-size: 9.5pt; }
pre { background: #f6f8fa; padding: 8px; border: 1px solid #ddd; white-space: pre-wrap; }
blockquote { border-left: 3px solid #1a5fb4; margin: 8px 0; padding: 4px 12px; background: #f5f9ff; }
a { color: #1a5fb4; }
"""


def extract_body(html_text: str) -> str:
    m = re.search(r"<body[^>]*>(.*)</body>", html_text, flags=re.I | re.S)
    return m.group(1) if m else html_text


def split_sections(body: str) -> list[tuple[str, str]]:
    """Split on h2; preamble (with h1) becomes index."""
    parts = re.split(r"(<h2\b[^>]*>.*?</h2>)", body, flags=re.I | re.S)
    sections: list[tuple[str, str]] = []
    preamble = parts[0]
    h1 = re.search(r"<h1\b[^>]*>(.*?)</h1>", preamble, flags=re.I | re.S)
    title = h1.group(1) if h1 else "Cover"
    sections.append((title, preamble))
    i = 1
    while i < len(parts):
        heading = parts[i]
        content = parts[i + 1] if i + 1 < len(parts) else ""
        hm = re.search(r"<h2\b[^>]*>(.*?)</h2>", heading, flags=re.I | re.S)
        title = hm.group(1) if hm else f"Section-{i}"
        sections.append((title, heading + content))
        i += 2
    return sections


def plain_title(title_html: str) -> str:
    t = re.sub(r"<[^>]+>", "", title_html)
    return html_lib.unescape(t).strip()


def sanitize_html_for_hhc(fragment: str) -> str:
    """Normalize tags that confuse the ancient HHC SGML parser."""
    fragment = re.sub(r"<hr\s*/?>", "<hr>", fragment, flags=re.I)
    fragment = re.sub(
        r"<img\b([^>]*?)(/?)\s*>",
        lambda m: "<img" + m.group(1).rstrip() + ">",
        fragment,
        flags=re.I,
    )
    # Escape non-tag angle brackets like <版本> inside code/text.
    def _escape_bad(m: re.Match[str]) -> str:
        inner = m.group(0)
        name = re.match(r"</?\s*([^\s>/]*)", inner)
        token = (name.group(1) if name else "") or ""
        if token.startswith("!--"):
            return inner
        if re.match(r"^[A-Za-z!][A-Za-z0-9:-]*$", token):
            return inner
        return inner.replace("<", "&lt;").replace(">", "&gt;")
    fragment = re.sub(r"</?[^>]+>", _escape_bad, fragment)
    return fragment


def page_html(title: str, body: str, lang: str, *, charset: str = "utf-8") -> str:
    body = sanitize_html_for_hhc(body)
    return (
        "<!DOCTYPE HTML PUBLIC \"-//W3C//DTD HTML 4.01 Transitional//EN\">\n"
        f'<html lang="{lang}"><head><meta http-equiv="Content-Type" content="text/html; charset={charset}">\n'
        f"<title>{html_lib.escape(plain_title(title))}</title>\n"
        f"<style type=\"text/css\">{CSS}</style></head><body>\n"
        f"{body}\n"
        "</body></html>\n"
    )


def write_hhc(path: Path, entries: list[tuple[str, str]]) -> None:
    lines = [
        '<!DOCTYPE HTML PUBLIC "-//IETF//DTD HTML//EN">',
        "<HTML>",
        "<HEAD>",
        '<meta name="GENERATOR" content="Microsoft&reg; HTML Help Workshop 4.1">',
        "<!-- Sitemap 1.0 -->",
        "</HEAD><BODY>",
        '<OBJECT type="text/site properties">',
        '	<param name="Window Styles" value="0x800025">',
        '	<param name="ImageType" value="Folder">',
        "</OBJECT>",
        "<UL>",
    ]
    for name, local in entries:
        safe_name = html_lib.escape(name, quote=True)
        lines.append('	<LI> <OBJECT type="text/sitemap">')
        lines.append(f'		<param name="Name" value="{safe_name}">')
        lines.append(f'		<param name="Local" value="{local}">')
        lines.append("		</OBJECT>")
    lines += ["</UL>", "</BODY></HTML>"]
    # Write HHC as GBK so Name values match system code page expectations
    text = "\r\n".join(lines) + "\r\n"
    try:
        path.write_bytes(text.encode("gbk"))
    except UnicodeEncodeError:
        path.write_text(text, encoding="utf-8-sig")


def write_hhk(path: Path, entries: list[tuple[str, str]]) -> None:
    lines = [
        '<!DOCTYPE HTML PUBLIC "-//IETF//DTD HTML//EN">',
        "<HTML>",
        "<HEAD>",
        '<meta name="GENERATOR" content="Microsoft&reg; HTML Help Workshop 4.1">',
        "<!-- Sitemap 1.0 -->",
        "</HEAD><BODY>",
        "<UL>",
    ]
    for name, local in entries:
        safe_name = html_lib.escape(name, quote=True)
        lines.append('	<LI> <OBJECT type="text/sitemap">')
        lines.append(f'		<param name="Name" value="{safe_name}">')
        lines.append(f'		<param name="Local" value="{local}">')
        lines.append("		</OBJECT>")
    lines += ["</UL>", "</BODY></HTML>"]
    text = "\r\n".join(lines) + "\r\n"
    try:
        path.write_bytes(text.encode("gbk"))
    except UnicodeEncodeError:
        path.write_text(text, encoding="utf-8-sig")


def write_hhp(
    path: Path,
    *,
    compiled_name: str,
    title: str,
    language: str,
    files: list[str],
    default_topic: str,
) -> None:
    files_block = "\r\n".join(files)
    content = (
        "[OPTIONS]\r\n"
        "Compatibility=1.1 or later\r\n"
        f"Compiled file={compiled_name}\r\n"
        "Contents file=toc.hhc\r\n"
        "Index file=index.hhk\r\n"
        f"Default topic={default_topic}\r\n"
        "Display compile progress=No\r\n"
        "Full-text search=Yes\r\n"
        f"Language={language}\r\n"
        f"Title={title}\r\n"
        "Binary TOC=Yes\r\n"
        "Default Window=Main\r\n"
        "\r\n"
        "[WINDOWS]\r\n"
        f'Main=,"toc.hhc","index.hhk","{default_topic}","{default_topic}",,,,,0x27520,,0x60300e,,,,,,,,0\r\n'
        "\r\n"
        "[FILES]\r\n"
        f"{files_block}\r\n"
    )
    try:
        path.write_bytes(content.encode("gbk"))
    except UnicodeEncodeError:
        path.write_text(content, encoding="utf-8-sig")


def copy_assets(src_dir: Path, dst_dir: Path) -> list[str]:
    if dst_dir.exists():
        shutil.rmtree(dst_dir)
    shutil.copytree(src_dir, dst_dir)
    # drop empty placeholders
    for junk in dst_dir.rglob('_missing.txt'):
        try:
            junk.unlink()
        except OSError:
            pass
    rels: list[str] = []
    for p in sorted(dst_dir.rglob("*")):
        if p.is_file():
            rels.append(str(p.relative_to(dst_dir.parent)).replace("/", "\\"))
    return rels


def write_text_file(path: Path, text: str, *, prefer_gbk: bool) -> None:
    if prefer_gbk:
        try:
            path.write_bytes(text.encode("gbk"))
            return
        except UnicodeEncodeError:
            pass
    path.write_text(text, encoding="utf-8")


def build_one(
    *,
    html_src: Path,
    assets_src: Path,
    assets_dirname: str,
    out_chm: Path,
    title: str,
    lang_html: str,
    language_code: str,
    staging_name: str,
    compiled_ascii: str,
    prefer_gbk: bool,
) -> Path:
    if not html_src.is_file():
        raise FileNotFoundError(html_src)
    if not assets_src.is_dir():
        raise FileNotFoundError(assets_src)

    staging = BUILD / staging_name
    if staging.exists():
        shutil.rmtree(staging)
    staging.mkdir(parents=True)

    body = extract_body(html_src.read_text(encoding="utf-8"))
    sections = split_sections(body)

    toc_entries: list[tuple[str, str]] = []
    file_list: list[str] = []

    for idx, (title_html, content) in enumerate(sections):
        name = plain_title(title_html)
        fname = "index.html" if idx == 0 else f"topic_{idx:02d}.html"
        page = page_html(name, content, lang_html, charset=("gb2312" if prefer_gbk else "utf-8"))
        write_text_file(staging / fname, page, prefer_gbk=prefer_gbk)
        toc_entries.append((name, fname))
        file_list.append(fname)

    asset_files = copy_assets(assets_src, staging / assets_dirname)
    file_list.extend(asset_files)

    write_hhc(staging / "toc.hhc", toc_entries)
    write_hhk(staging / "index.hhk", toc_entries)
    write_hhp(
        staging / "project.hhp",
        compiled_name=compiled_ascii,
        title=title,
        language=language_code,
        files=file_list,
        default_topic="index.html",
    )

    hhc = None
    for cand in DEFAULT_HHC_CANDIDATES:
        if cand is not None and cand.is_file():
            hhc = cand
            break
    if hhc is None:
        from shutil import which
        found = which("hhc.exe") or which("hhc")
        hhc = Path(found) if found else None
    if hhc is None or not hhc.is_file():
        raise FileNotFoundError("hhc.exe not found; set HHC_EXE or install HTML Help Workshop")

    print(f"[chm] compiling {staging / 'project.hhp'} with {hhc}")
    proc = subprocess.run(
        [str(hhc), "project.hhp"],
        cwd=str(staging),
        capture_output=True,
    )
    out = (proc.stdout or b"") + b"\n" + (proc.stderr or b"")
    log_path = BUILD / f"{staging_name}_hhc_log.txt"
    log_path.write_bytes(out)
    try:
        print(out.decode("gbk", errors="replace"))
    except Exception:
        print(out.decode("utf-8", errors="replace"))
    print(f"[chm] hhc exit={proc.returncode} log={log_path}")

    compiled = staging / compiled_ascii
    if not compiled.is_file():
        raise RuntimeError(f"CHM not produced (exit={proc.returncode}). See {log_path}")

    out_chm.parent.mkdir(parents=True, exist_ok=True)
    if out_chm.exists():
        out_chm.unlink()
    shutil.copy2(compiled, out_chm)
    print(f"[chm] wrote {out_chm} ({out_chm.stat().st_size} bytes)")
    return out_chm


def main() -> int:
    zh_out = DOCS / "OpenStrata2D用户说明书.chm"
    en_out = DOCS / "OpenStrata2D_User_Manual.chm"

    build_one(
        html_src=DOCS / "OpenStrata2D用户说明书.html",
        assets_src=DOCS / "manual-assets",
        assets_dirname="manual-assets",
        out_chm=zh_out,
        title="OpenStrata2D 用户说明书",
        lang_html="zh-CN",
        language_code="0x804 Chinese (Simplified PRC)",
        staging_name="zh",
        compiled_ascii="OpenStrata2D_User_Manual_zh.chm",
        prefer_gbk=True,
    )
    build_one(
        html_src=DOCS / "OpenStrata2D_User_Manual.html",
        assets_src=DOCS / "manual-assets-en",
        assets_dirname="manual-assets-en",
        out_chm=en_out,
        title="OpenStrata2D User Manual",
        lang_html="en",
        language_code="0x409 English (United States)",
        staging_name="en",
        compiled_ascii="OpenStrata2D_User_Manual_en.chm",
        prefer_gbk=False,
    )
    print("[chm] done")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
