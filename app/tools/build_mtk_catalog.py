#!/usr/bin/env python3
"""Build the built-in MediaTek authorization library used by VioletToolBox.

The password-free source archive is copied verbatim (so its contents stay
byte-identical for auditing) and a compact, deterministic catalog is generated
for the "MTK专区" page.
"""

from __future__ import annotations

import hashlib
import io
import json
import os
import re
import shutil
import sys
import zipfile
from datetime import datetime, timezone
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / "VioletToolBox-3.7.0" / "VioletToolBox"
OUT_DIR = PROJECT / "MTK"
SOURCE_ARCHIVE = Path(os.environ.get("MTK_AUTH_ZIP", "授权文件..zip"))
OUT_ARCHIVE = OUT_DIR / "mtk_authorization_library.zip"
OUT_CATALOG = OUT_DIR / "catalog.json"


VENDOR_LABELS = {
    "Comm": "通用",
    "OPPO": "OPPO",
    "Realme": "Realme",
}


def classify_file(name: str) -> tuple[str, str]:
    lower = name.lower()
    if lower.endswith("_da1.bin"):
        return "DA1", "DA1 下载代理（第一阶段）"
    if lower.endswith("_da2.bin"):
        return "DA2", "DA2 下载代理（主阶段）"
    if lower == "da_x.bin":
        return "DA_X", "XFlash 协议扩展载荷"
    if lower == "da_xml.bin":
        return "DA_XML", "XML 协议扩展载荷"
    if lower == "extloader.bin":
        return "EXTLOADER", "扩展加载器"
    if lower == "preloader_raw.img":
        return "PRELOADER", "Preloader 引导镜像"
    if lower == "espresso.json":
        return "ESPRESSO_CONFIG", "DA2 配置描述"
    if lower.startswith("espresso") and lower.endswith(".bin"):
        return "ESPRESSO", "DA2 载荷"
    if lower.endswith("_payload.bin"):
        return "BROM_PAYLOAD", "BROM 漏洞载荷"
    if lower.endswith(".auth"):
        return "AUTH", "SLA 认证文件"
    if lower.endswith("_brom.auth"):
        return "AUTH", "BROM 认证文件"
    return "OTHER", "其他文件"


def parse_identity(bundle_id: str) -> tuple[str, list[str], str]:
    prefix, rest = bundle_id.split("_", 1)
    vendor = prefix if prefix in VENDOR_LABELS else "Comm"
    tokens = rest.split("_")
    # The trailing token is a 16-hex-digit content hash in every archive name.
    if tokens and re.fullmatch(r"[0-9A-Fa-f]{16}", tokens[-1]):
        bundle_hash = tokens[-1].upper()
        tokens = tokens[:-1]
    else:
        bundle_hash = ""
    chips: list[str] = []
    exclusions = {"modem", "chromebook", "voiceassistant"}
    for token in tokens:
        if token.lower() in exclusions:
            continue
        if re.fullmatch(r"MT[0-9A-Za-z]+", token):
            chips.append(token.upper())
        elif re.fullmatch(r"\d{4}[A-Za-z]?", token):
            chips.append("MT" + token.upper())
        elif token:
            chips.append(token)
    if not chips:
        chips = ["MTK"]
    return vendor, chips, bundle_hash


def read_bundle(raw: bytes) -> list[dict]:
    files: list[dict] = []
    with zipfile.ZipFile(io.BytesIO(raw), "r") as inner:
        bad = inner.testzip()
        if bad is not None:
            raise ValueError(f"CRC check failed for {bad}")
        for entry in sorted(inner.infolist(), key=lambda e: e.filename.lower()):
            if entry.is_dir():
                continue
            data = inner.read(entry)
            role, role_label = classify_file(entry.filename)
            files.append(
                {
                    "name": entry.filename,
                    "role": role,
                    "roleLabel": role_label,
                    "size": len(data),
                    "sha256": hashlib.sha256(data).hexdigest(),
                }
            )
    return files


def main() -> int:
    if not SOURCE_ARCHIVE.exists():
        print(f"Source archive not found: {SOURCE_ARCHIVE}", file=sys.stderr)
        return 1
    OUT_DIR.mkdir(parents=True, exist_ok=True)

    archive_bytes = SOURCE_ARCHIVE.read_bytes()
    source_sha = hashlib.sha256(archive_bytes).hexdigest()
    shutil.copyfile(SOURCE_ARCHIVE, OUT_ARCHIVE)
    print(f"Copied authorization library: {OUT_ARCHIVE} ({len(archive_bytes)} bytes)")

    bundles: list[dict] = []
    total_bytes = 0
    total_files = 0
    unique_hashes: set[str] = set()

    with zipfile.ZipFile(io.BytesIO(archive_bytes), "r") as outer:
        bad = outer.testzip()
        if bad is not None:
            raise ValueError(f"CRC check failed for outer archive entry {bad}")
        for entry in sorted(outer.infolist(), key=lambda e: e.filename.lower()):
            if entry.is_dir() or not entry.filename.lower().endswith(".zip"):
                continue
            bundle_id = Path(entry.filename).stem
            raw = outer.read(entry)
            files = read_bundle(raw)
            vendor, chips, bundle_hash = parse_identity(bundle_id)
            vendor_label = VENDOR_LABELS.get(vendor, vendor)
            chip_label = " / ".join(chips)
            if bundle_hash:
                display_name = f"{vendor_label} · {chip_label} · {bundle_hash}"
            else:
                display_name = f"{vendor_label} · {chip_label}"
            total_bytes += sum(f["size"] for f in files)
            total_files += len(files)
            for f in files:
                unique_hashes.add(f["sha256"])
            bundles.append(
                {
                    "id": bundle_id,
                    "vendor": vendor,
                    "vendorLabel": vendor_label,
                    "chips": chips,
                    "chipLabel": chip_label,
                    "hash": bundle_hash,
                    "displayName": display_name,
                    "files": files,
                    "hasPreloader": any(f["role"] == "PRELOADER" for f in files),
                    "hasAuth": any(f["role"] == "AUTH" for f in files),
                    "totalBytes": sum(f["size"] for f in files),
                }
            )

    vendor_order = {"Comm": 0, "OPPO": 1, "Realme": 2}
    bundles.sort(
        key=lambda b: (
            vendor_order.get(b["vendor"], 99),
            b["chips"][0] if b["chips"] else "",
            b["id"],
        )
    )

    catalog = {
        "schemaVersion": 1,
        "name": "紫罗兰 MTK 授权文件库",
        "sourceArchive": SOURCE_ARCHIVE.name,
        "sourceArchiveSha256": source_sha,
        "generatedAt": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "archiveFile": OUT_ARCHIVE.name,
        "archiveBytes": len(archive_bytes),
        "bundleCount": len(bundles),
        "fileCount": total_files,
        "totalBytes": total_bytes,
        "uniqueFileCount": len(unique_hashes),
        "bundles": bundles,
    }
    OUT_CATALOG.write_text(
        json.dumps(catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    print(
        f"Catalog: {OUT_CATALOG} | {len(bundles)} bundles, {total_files} files, "
        f"{total_bytes / (1024 * 1024):.2f} MiB uncompressed"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
