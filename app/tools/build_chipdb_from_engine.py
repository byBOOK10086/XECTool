#!/usr/bin/env python3
"""Rebuild MTK chip metadata from the bundled mtkclient engine's real
brom_config.hwconfig table, keeping DA load-address hints from the previous
chipdb.json for matching dacodes.

Why this exists:
  * mtkclient selects a DA entry by Chipconfig.dacode, while Penumbra matches
    the DA entry's hw_code to the SoC's dacode. Both therefore need the
    wrapper entry's hw code to be the model's dacode (e.g. MT6768 -> 0x6768),
    NOT the BROM hwconfig key (MT6768's BROM key is 0x0707).
  * Protocol must follow Chipconfig.damode (3=Legacy, 5=XFlash, 6=XML), so
    mtkclient chooses the right DAloader (DALegacy / DAXFlash / DAXML) and
    the UI knows which engine can handle the bundle.
  * The old generator derived hwcode from dacode but then looked up address
    hints by dacode, and created some incomplete alias rows; this generator
    normalises aliases by both engine name tokens and dacode.
"""

from __future__ import annotations

import collections
import copy
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
ENGINE = ROOT / "_build" / "mtkclient_portable" / "engine"
sys.path.insert(0, str(ENGINE))
import mtkclient.config.brom_config as bc  # noqa: E402

OUT = ROOT / "VioletToolBox-3.7.0" / "VioletToolBox" / "MTK" / "chipdb.json"
CATALOG = OUT.with_name("catalog.json")
BACKUP = ROOT / "_build" / "chipdb.before_engine_sync.json"

DAMODE_NAMES = {3: "LEGACY", 5: "XFLASH", 6: "XML"}
PROTO_NAMES = {3: "Legacy", 5: "XFlash", 6: "XML"}
DEFAULTS = {
    "Legacy": (0x200000, 0x80000000),
    "XFlash": (0x200000, 0x40000000),
    "XML": (0x2000000, 0x40000000),
}


def tokens(name: str) -> list[str]:
    result = []
    for part in re.split(r"[/,\s]+", name or ""):
        part = part.strip().upper()
        if part and part not in result:
            result.append(part)
        if part.isdigit():
            alias = "MT" + part
            if alias not in result:
                result.append(alias)
    return result


def main() -> int:
    old = json.loads(OUT.read_text(encoding="utf-8"))
    if not BACKUP.exists():
        BACKUP.write_text(json.dumps(old, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    old_by_dacode: dict[int, dict] = {}
    for info in old.values():
        if info.get("hwcode") and info.get("da1") and info.get("da2"):
            old_by_dacode.setdefault(int(info["hwcode"]), info)

    out: dict[str, dict] = {}
    engine_by_dacode: dict[int, dict] = {}
    engine_rows = []
    for key, cfg in sorted(bc.hwconfig.items()):
        dacode = int(getattr(cfg, "dacode", 0) or 0)
        if not dacode:
            continue
        damode = int(getattr(cfg, "damode", 3))
        proto = PROTO_NAMES.get(damode, "XFlash")
        toks = tokens(getattr(cfg, "name", "") or "")
        hint = None
        # Prefer an old alias whose stored dacode equals this entry's dacode
        # (old chipdb stored dacode in hwcode).
        for tok in toks:
            oe = old.get(tok)
            if oe and int(oe.get("hwcode", 0)) == dacode and oe.get("da1") and oe.get("da2"):
                hint = oe
                break
        if hint is None and old_by_dacode.get(dacode) is not None:
            hint = old_by_dacode[dacode]
        if hint is not None:
            da1, da2 = int(hint.get("da1", 0)), int(hint.get("da2", 0))
            sig1, sig2 = int(hint.get("da1sig", 0x100) or 0x100), int(hint.get("da2sig", 0x100) or 0x100)
            profile = hint.get("profile")
        else:
            da1, da2 = DEFAULTS[proto]
            sig1 = sig2 = 0x100
            profile = None
        if not da1 or not da2:
            da1, da2 = DEFAULTS[proto]
        info = {
            "hwcode": dacode,  # DA container entry hw_code = dacode (looked up by mtkclient)
            "protocol": proto,
            "damode": DAMODE_NAMES.get(damode, "XFLASH"),
            "da1": da1,
            "da2": da2,
            "da1sig": sig1,
            "da2sig": sig2,
        }
        if profile:
            info["profile"] = profile
        engine_row = {"key": key, "name": getattr(cfg, "name", ""), "tokens": toks, "dacode": dacode,
                      "damode": damode, "proto": proto, "payload": getattr(cfg, "loader", None)}
        engine_rows.append(engine_row)
        engine_by_dacode.setdefault(dacode, info)
        for tok in toks:
            # 不同 BROM 配置可能共享型号词（例如 MT6880/MT6890 既属于
            # MT6885 家族，又是 Modem 配置）。保留最先出现的完整主芯片
            # 映射，避免把 Modem 的 dacode 覆盖到正常机型的别名上。
            out.setdefault(tok, copy.deepcopy(info))
        # Modem 是独立 dacode（0x0992）的平台，但型号词与 MT6885 家族重叠。
        # 给带 Modem 的授权包保留专用别名，供 ResolveBundle 按包名优先匹配。
        if "modem" in (getattr(cfg, "name", "") or "").lower():
            for tok in toks:
                if tok != "MODEM":
                    out.setdefault(f"{tok} MODEM", copy.deepcopy(info))

    # Keep aliases that existed in the old chipdb. For aliases without an
    # engine name match, map by dacode to the engine entry; if the engine has
    # no such dacode (MT6725/MT6775 today), retain the old metadata so it is
    # still selectable and can be tried with Antumbra.
    for tok, oe in old.items():
        T = tok.upper()
        if T in out:
            continue
        dacode = int(oe.get("hwcode", 0) or 0)
        if dacode in engine_by_dacode:
            out[T] = copy.deepcopy(engine_by_dacode[dacode])
            continue
        proto = oe.get("protocol") or "XFlash"
        damode = oe.get("damode") or ("XML" if proto == "XML" else "LEGACY" if proto == "Legacy" else "XFLASH")
        da1, da2 = int(oe.get("da1", 0) or 0), int(oe.get("da2", 0) or 0)
        if not da1 or not da2:
            da1, da2 = DEFAULTS.get(proto, (0x200000, 0x40000000))
        out[T] = {
            "hwcode": dacode,
            "protocol": proto,
            "damode": damode,
            "da1": da1,
            "da2": da2,
            "da1sig": int(oe.get("da1sig", 0x100) or 0x100),
            "da2sig": int(oe.get("da2sig", 0x100) or 0x100),
        }
        if oe.get("profile"):
            out[T]["profile"] = oe["profile"]

    # Ensure every catalog chip token has a row; report anything unresolvable.
    catalog = json.loads(CATALOG.read_text(encoding="utf-8"))
    missing = []
    for b in catalog["bundles"]:
        for tok in b["chips"]:
            if tok.strip().upper() not in out:
                missing.append((b["id"], tok))
    OUT.write_text(json.dumps(dict(sorted(out.items())), ensure_ascii=False, indent=1) + "\n", encoding="utf-8")

    print(f"wrote {OUT} ({len(out)} aliases)")
    print(f"engine rows={len(engine_rows)}; dacodes={len(engine_by_dacode)}")
    print("protocol counts (aliases):", collections.Counter(v["protocol"] for v in out.values()))
    print("engine payload missing count:", sum(1 for r in engine_rows if r["payload"] is None and r["damode"] != 6))
    if missing:
        print("MISSING CATALOG TOKENS:", missing)
    for token in ("MT6768", "MT6765", "MT6771", "MT6895", "MT6991", "MT6989", "MT6835", "MT6750", "MT6758", "MT8173", "MT6725"):
        print(token, out.get(token))
    return 1 if missing else 0


if __name__ == "__main__":
    raise SystemExit(main())
