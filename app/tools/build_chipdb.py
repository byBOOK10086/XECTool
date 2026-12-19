#!/usr/bin/env python3
"""Build the chip metadata table used to wrap split DA1/DA2 files into a
standard MTK_DOWNLOAD_AGENT DA container for the MTK专区 engine.

Sources (all used as build-time reference only):
  * mtkclient brom_config.py             -> chip name -> hw code / protocol
  * mtkclient MTK_DA_V5/V6.bin containers -> exact DA1/DA2 load addresses
  * mtk-escape sample DA containers       -> additional load addresses
  * archive espresso.json profiles        -> DA2 base address hints
"""

from __future__ import annotations

import glob
import io
import json
import os
import re
import struct
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ANALYSIS = ROOT / "_analysis"
OUT = ROOT / "VioletToolBox-3.7.0" / "VioletToolBox" / "MTK" / "chipdb.json"


def parse_mtkclient_config(path: Path) -> dict[str, dict]:
    src = path.read_text(encoding="utf-8")
    matches = list(re.finditer(r"^\s+(0x[0-9A-Fa-f]+):\s*Chipconfig\(", src, re.M))
    chips: dict[str, dict] = {}
    for i, m in enumerate(matches):
        start = m.start()
        end = matches[i + 1].start() if i + 1 < len(matches) else len(src)
        body = src[start:end]
        nm = re.search(r'name="([^"]+)"', body)
        if not nm:
            continue
        dacode = re.search(r"dacode\s*=\s*(0x[0-9A-Fa-f]+)", body)
        damode = re.search(r"damode\s*=\s*DAmodes\.(\w+)", body)
        name = nm.group(1).upper()
        hwcode = int(dacode.group(1), 16) if dacode else int(m.group(1), 16)
        damode_value = damode.group(1) if damode else ""
        for part in name.split("/"):
            part = part.strip().upper()
            if part:
                chips[part] = {"hwcode": hwcode, "damode": damode_value}
    return chips


def parse_da_container(path: Path) -> dict[int, dict]:
    d = path.read_bytes()
    if d[:18] != b"MTK_DOWNLOAD_AGENT":
        return {}
    version, magic, count = struct.unpack_from("<III", d, 96)
    off = 108
    out: dict[int, dict] = {}
    for _ in range(count):
        if version == 4:
            _, hw, hwsub, hwver, swver, res, feat, idx, rc = struct.unpack_from(
                "<HHHHHHIHH", d, off
            )
            off += 20
        else:
            _, hw, hwver, swver, feat, idx, rc = struct.unpack_from("<HHHHIHH", d, off)
            hwsub = 0
            off += 16
        regs = [struct.unpack_from("<IIIII", d, off + j * 20) for j in range(rc)]
        off += 20 * 10
        if rc >= 3 and regs[2][2]:
            out[hw] = {
                "da1": regs[1][2],
                "da2": regs[2][2],
                "da1sig": regs[1][4] or 0x100,
                "da2sig": regs[2][4] or 0x100,
            }
    return out


def load_espresso_hints() -> tuple[dict[int, int], dict[int, str]]:
    da2_base: dict[int, int] = {}
    profiles: dict[int, str] = {}
    outer = zipfile.ZipFile(os.environ.get("MTK_AUTH_ZIP", "授权文件..zip"))
    for entry in outer.namelist():
        if not entry.endswith(".zip"):
            continue
        iz = zipfile.ZipFile(io.BytesIO(outer.read(entry)))
        for name in iz.namelist():
            if name.lower().endswith("espresso.json"):
                try:
                    data = json.loads(iz.read(name).decode("utf-8-sig"))
                except Exception:
                    continue
                const = data.get("Constants", {})
                hw = const.get("HardwareCode")
                base = const.get("Da2BaseAddress")
                if hw:
                    try:
                        hw_int = int(str(hw), 16)
                        profiles[hw_int] = data.get("Profile", "")
                        if base:
                            da2_base[hw_int] = int(str(base), 16)
                    except ValueError:
                        pass
    return da2_base, profiles


def main() -> int:
    cfg = parse_mtkclient_config(ANALYSIS / "mtkclient" / "mtkclient__config__brom_config.py")
    addr: dict[int, dict] = {}
    for p in (ANALYSIS / "MTK_DA_V5.bin", ANALYSIS / "MTK_DA_V6.bin"):
        addr.update(parse_da_container(p))
    for p in glob.glob(str(ANALYSIS / "mtk-escape" / "*.bin")):
        addr.update(parse_da_container(Path(p)))
    da2_base_hints, profiles = load_espresso_hints()

    xml_default_da1 = 0x2000000
    xml_default_da2 = 0x40000000
    xflash_default = {"da1": 0x200000, "da2": 0x40000000}
    legacy_default = {"da1": 0x200000, "da2": 0x80000000}

    chips: dict[str, dict] = {}
    for name, info in sorted(cfg.items()):
        hw = info["hwcode"]
        entry = {"hwcode": hw, "protocol": "XML", "damode": info["damode"]}
        if hw in addr:
            entry.update(addr[hw])
            entry["protocol"] = "XML" if hw not in _v5_hw() else "XFlash"
        elif info["damode"].upper() == "XFLASH":
            entry.update(xflash_default)
            entry["protocol"] = "XFlash"
        elif info["damode"].upper() == "LEGACY":
            entry.update(legacy_default)
            entry["protocol"] = "Legacy"
        else:
            entry.update({"da1": xml_default_da1, "da2": da2_base_hints.get(hw, xml_default_da2)})
            entry["protocol"] = "XML"
        if hw in da2_base_hints:
            entry["da2"] = da2_base_hints[hw]
        if hw in profiles and profiles[hw]:
            entry["profile"] = profiles[hw]
        entry.setdefault("da1sig", 0x100)
        entry.setdefault("da2sig", 0x100)
        chips[name] = entry

    # Known address profiles for chips absent from mtkclient's name table.
    manual_aliases = {
        "MT6765": 0x6765,
        "MT8768T": 0x6765,
        "MT6762": 0x6761,
        "MT8766B": 0x6761,
        "MT8761": 0x6761,
        "MT3369": 0x6761,
        "MT6789": 0x1208,
        "MT8781V": 0x1208,
        "MT6835": 0x1209,
        "MT6799": 0x6799,
    }
    for name, hwcode in manual_aliases.items():
        if name not in chips:
            base = next((v for k, v in chips.items() if v["hwcode"] == hwcode), None)
            chips[name] = {
                "hwcode": hwcode,
                "damode": base.get("damode", "XML") if base else "XML",
            }

    # Fill direct numeric names (MTxxxx) for every hw code seen in DA metadata.
    for hwcode in list(addr) + [0x1208, 0x1209, 0x6765]:
        auto_name = f"MT{hwcode:04X}"
        if auto_name not in chips:
            chips[auto_name] = {"hwcode": hwcode, "damode": ""}

    extra = {
        "MT6991": {"hwcode": 0x1357, "da1": 0x2000000, "da2": 0x80000000, "protocol": "XML"},
        "MT6993": {"hwcode": 0x1471, "da1": 0x2000000, "da2": 0x80000000, "protocol": "XML"},
        "MT6989": {"hwcode": 0x1236, "da1": 0x2000000, "da2": 0x40000000, "protocol": "XML"},
    }
    for name, info in extra.items():
        if name not in chips:
            info.setdefault("da1sig", 0x100)
            info.setdefault("da2sig", 0x100)
            chips[name] = info

    OUT.write_text(json.dumps(chips, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    print(f"wrote {OUT} ({len(chips)} chips)")
    for n in ("MT6895", "MT6993", "MT6765", "MT6983", "MT6886", "MT6789", "MT6991"):
        print(n, chips.get(n))
    return 0


def _v5_hw() -> set[int]:
    return set(parse_da_container(ANALYSIS / "MTK_DA_V5.bin"))


if __name__ == "__main__":
    raise SystemExit(main())
