#!/usr/bin/env python3
"""Validate the shared cross-platform format vectors in tests/vectors.

This is the macOS-side consumer: it checks that the vector files parse and have
the documented shape, and (for .pet manifests) re-implements the core manifest
rules in Python so that the vectors cannot drift away from a second
implementation. Wiring the vectors into the Swift client itself is future work;
until then run this script from the repository root:

    python3 macos/tests/check_vectors.py
"""
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
VECTORS = ROOT / "tests" / "vectors"
errors = []


def fail(message):
    errors.append(message)


def load(name):
    with open(VECTORS / name, encoding="utf-8") as handle:
        return json.load(handle)


# ---- note content -------------------------------------------------------

BLOCK_KINDS = {"text", "code", "list", "table"}
INLINE_KINDS = {"run", "line", "check", "image"}


def check_block(block, where):
    if not isinstance(block, dict) or block.get("kind") not in BLOCK_KINDS:
        return fail(f"{where}: bad block kind")
    kind = block["kind"]
    if kind in ("text", "code"):
        if not isinstance(block.get("inlines"), list):
            fail(f"{where}: {kind} block needs inlines[]")
        for inline in block.get("inlines", []):
            if inline.get("kind") not in INLINE_KINDS:
                fail(f"{where}: bad inline kind {inline.get('kind')!r}")
    else:
        items = block.get("items")
        if not isinstance(items, list):
            return fail(f"{where}: {kind} block needs items[][]")
        if kind == "table" and (not isinstance(block.get("columns"), int) or block["columns"] < 1):
            fail(f"{where}: table needs columns >= 1")
        for index, item in enumerate(items):
            if not isinstance(item, list):
                fail(f"{where}: items[{index}] must be an array of blocks")
                continue
            for child in item:
                check_block(child, f"{where}.items[{index}]")


def check_notes():
    doc = load("note-content.json")
    cases = doc.get("cases")
    if not isinstance(cases, list) or not cases:
        return fail("note-content.json: no cases")
    names = set()
    for case in cases:
        name = case.get("name")
        if not name or name in names:
            fail(f"note-content.json: missing or duplicate case name {name!r}")
        names.add(name)
        for key in ("blocks", "expected"):
            if key in case:
                for block in case[key]:
                    check_block(block, f"note-content/{name}/{key}")


# ---- pet manifest -------------------------------------------------------

ID = re.compile(r"\A[a-z0-9][a-z0-9-]{0,48}\Z")
COLOUR = re.compile(r"\A#[0-9a-fA-F]{6}\Z")
PNG_PATH = re.compile(r"\A(?:[A-Za-z0-9_-]+/)*[A-Za-z0-9_-]+\.png\Z", re.I)


def model_valid(case, reserved):
    """Minimal Python model of the manifest rules (SPEC.md, .pet format)."""
    archive = case.get("archive", {})
    if archive.get("omitManifest") or archive.get("duplicateManifest") or archive.get("manifestPadBytes", 0) > 0:
        return False
    manifest, files = case["manifest"], case["files"]
    if manifest.get("schemaVersion") not in (1, 2, 3):
        return False
    if manifest["schemaVersion"] == 3 and not isinstance(manifest.get("neutral"), dict):
        return False
    pet_id = manifest.get("id")
    if not isinstance(pet_id, str) or not ID.match(pet_id) or pet_id in reserved:
        return False
    for key, limit in (("name", 60),):
        value = manifest.get(key)
        if not isinstance(value, str) or not value.strip() or len(value.strip()) > limit:
            return False
    if len(manifest.get("description", "")) > 300:
        return False
    theme = manifest.get("theme")
    if not isinstance(theme, dict) or not (0 < len(str(theme.get("name", "")).strip()) <= 35):
        return False
    if not all(COLOUR.match(str(theme.get(key, ""))) for key in ("accent", "background", "surface")):
        return False
    animations = manifest.get("animations")
    if not isinstance(animations, list) or not 1 <= len(animations) <= 24:
        return False
    seen = set()
    for clip in animations:
        title = str(clip.get("name", "")).strip()
        if not title or len(title) > 60 or title.lower() in seen:
            return False
        seen.add(title.lower())
        bounds = {"frameWidth": (1, 2048), "frameHeight": (1, 2048), "columns": (1, 64), "frameCount": (1, 480), "fps": (1, 60)}
        for key, (low, high) in bounds.items():
            value = clip.get(key)
            if not isinstance(value, int) or isinstance(value, bool) or not low <= value <= high:
                return False
        sheets = clip.get("sheets")
        if sheets is not None:
            if not 1 <= len(sheets) <= 12:
                return False
            if sum(sheet.get("frames", 0) for sheet in sheets) != clip["frameCount"]:
                return False
            entries = [(sheet["file"], sheet["frames"]) for sheet in sheets]
        else:
            entries = [(clip.get("file", ""), clip["frameCount"])]
        for path, frames in entries:
            if not PNG_PATH.match(path) or path not in files:
                return False
            width, height = files[path]
            if width != clip["frameWidth"] * clip["columns"] or height != clip["frameHeight"] * -(-frames // clip["columns"]):
                return False
        viewport = clip.get("viewport")
        if viewport is not None:
            x, y, w, h = (viewport.get(k) for k in ("x", "y", "width", "height"))
            if not all(isinstance(v, (int, float)) and abs(v) <= 8192 for v in (x, y, w, h)):
                return False
            if w < 1 or h < 1 or x >= clip["frameWidth"] or y >= clip["frameHeight"] or x + w <= 0 or y + h <= 0:
                return False
    neutral = manifest.get("neutral")
    if neutral is not None:
        if not PNG_PATH.match(neutral.get("file", "")) or neutral["file"] not in files:
            return False
        if "blendFrames" in neutral and not 0 <= neutral["blendFrames"] <= 8:
            return False
    return True


def check_pets():
    doc = load("pet-manifest.json")
    reserved = set(doc.get("reservedIds", []))
    cases = doc.get("cases")
    if not isinstance(cases, list) or not cases:
        return fail("pet-manifest.json: no cases")
    names = set()
    for case in cases:
        name = case.get("name")
        if not name or name in names:
            fail(f"pet-manifest.json: missing or duplicate case name {name!r}")
        names.add(name)
        if case.get("expect") not in ("valid", "invalid"):
            fail(f"pet-manifest/{name}: expect must be valid|invalid")
            continue
        if not isinstance(case.get("manifest"), dict) or not isinstance(case.get("files"), dict):
            fail(f"pet-manifest/{name}: manifest and files are required")
            continue
        for path, size in case["files"].items():
            if not (isinstance(size, list) and len(size) == 2 and all(isinstance(n, int) and n > 0 for n in size)):
                fail(f"pet-manifest/{name}: files[{path!r}] must be [width,height]")
        if model_valid(case, reserved) != (case["expect"] == "valid"):
            fail(f"pet-manifest/{name}: Python model disagrees with expect={case['expect']}")


check_notes()
check_pets()
if errors:
    print("\n".join(errors))
    sys.exit(1)
print("vectors OK")
