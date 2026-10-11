#!/usr/bin/env python3
"""机械生成嵌入文档的 overview.md（无参速览）。

拼接策略：各章节的标题 + 每章前 N 行内容（到第一个空行后的段落或表格首行），
末尾附"调用 script_ref(section)/uis_ref(section) 获取全文"的索引。
生成结果人工可再精修；重跑会覆盖——精修后请将本文件视为一次性脚手架。

用法（仓库根）:  python tools/gen-docs-overview.py
"""
import io
import os
import re

ROOT = os.path.join(os.path.dirname(__file__), "..", "Docs", "Embedded")

TOOLS = {
    "script_ref": {
        "title": "# UCMD 脚本语言速览（机械生成）",
        "intro": "各章节全文经 `script_ref(section)` 获取；本速览为章节首段的自动拼接。",
    },
    "uis_ref": {
        "title": "# UIS 输入脚本速览（机械生成）",
        "intro": "各章节全文经 `uis_ref(section)` 获取；本速览为章节首段的自动拼接。",
    },
}

MAX_CHARS_PER_SECTION = 700


def first_block(text):
    """标题之后的第一个内容块（到首个空行），用于速览拼贴。"""
    lines = text.split("\n")
    body_start = 0
    for i, ln in enumerate(lines):
        if ln.startswith("#"):
            body_start = i + 1
            continue
        break
    chunk = []
    for ln in lines[body_start:]:
        if ln.strip() == "" and chunk:
            break
        if ln.strip():
            chunk.append(ln)
    out = "\n".join(chunk)
    return out[:MAX_CHARS_PER_SECTION]


def gen(tool):
    d = os.path.join(ROOT, tool)
    sections = sorted(
        f for f in os.listdir(d)
        if f.endswith(".md") and f != "overview.md"
    )
    meta = TOOLS[tool]
    parts = [meta["title"], "", meta["intro"], ""]
    parts.append("| section | 预览 |")
    parts.append("|---|---|")
    for f in sections:
        name = f[:-3]
        content = io.open(os.path.join(d, f), encoding="utf-8").read()
        preview = first_block(content).replace("\n", " ").replace("|", "\\|")
        if len(preview) > 200:
            preview = preview[:200] + "…"
        parts.append(f"| `{name}` | {preview} |")
    parts.append("")
    io.open(os.path.join(d, "overview.md"), "w", encoding="utf-8", newline="\n").write("\n".join(parts) + "\n")
    print(f"{tool}/overview.md regenerated ({len(sections)} sections)")


if __name__ == "__main__":
    for tool in TOOLS:
        gen(tool)
