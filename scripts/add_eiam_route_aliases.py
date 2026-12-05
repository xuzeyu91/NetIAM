#!/usr/bin/env python3
"""Add exact eIAM route attributes to the NetIAM actions that implement them.

Reads docs/parity/endpoint-map.json, finds the implementing C# method from the recorded
source line, and inserts an absolute HTTP method attribute with the eIAM path. Idempotent.
"""
from __future__ import annotations

import json
import re
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
MAP = ROOT / "docs" / "parity" / "endpoint-map.json"

ATTRIBUTE = {
    "GET": "HttpGet",
    "POST": "HttpPost",
    "PUT": "HttpPut",
    "DELETE": "HttpDelete",
    "PATCH": "HttpPatch",
}


def find_method_line(lines: list[str], source_line: int) -> int | None:
    """Return 0-based index of the first method declaration at/after source_line."""
    for index in range(source_line - 1, min(source_line + 12, len(lines))):
        candidate = lines[index]
        if re.search(r"\bpublic\b.*\b(Task<|IActionResult|IResult|ActionResult)", candidate):
            return index
    return None


def main() -> None:
    records = json.loads(MAP.read_text(encoding="utf-8"))
    aliases: dict[str, list[tuple[str, str]]] = defaultdict(list)
    skipped = 0
    for record in records:
        evidence = record["netiam_evidence"][0] if record["netiam_evidence"] else ""
        if not evidence or ":" not in evidence:
            skipped += 1
            continue
        source, line_text = evidence.rsplit(":", 1)
        if not source.startswith("src/") or not source.endswith(".cs"):
            skipped += 1
            continue
        try:
            source_line = int(line_text)
        except ValueError:
            skipped += 1
            continue
        method = record["method"]
        verb = ATTRIBUTE.get(method, "HttpGet")
        path = record["reference_path"].lstrip("/")
        if not path:
            skipped += 1
            continue
        aliases[source].append((f'[{verb}("/{path}")]', source_line))

    modified = 0
    for source, items in aliases.items():
        file = ROOT / source
        if not file.exists():
            print(f"skip missing source: {source}")
            continue
        text = file.read_text(encoding="utf-8")
        lines = text.splitlines()
        # Insert grouped by target method line, from bottom to top to preserve line indexes.
        grouped: dict[int, list[str]] = defaultdict(list)
        for attribute, source_line in items:
            if attribute in text:
                continue
            method_line = find_method_line(lines, source_line)
            if method_line is None:
                continue
            grouped[method_line].append(attribute)
        for method_line in sorted(grouped, reverse=True):
            attributes = sorted(set(grouped[method_line]))
            lines[method_line:method_line] = attributes
            modified += len(attributes)
        new_text = "\n".join(lines)
        if text.endswith("\n"):
            new_text += "\n"
        if new_text != text:
            file.write_text(new_text, encoding="utf-8")
            print(f"updated {source}: +{sum(len(v) for v in grouped.values())} aliases")

    print(f"inserted {modified} eIAM route aliases; skipped {skipped} non-controller endpoints")


if __name__ == "__main__":
    main()
