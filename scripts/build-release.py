#!/usr/bin/env python3
"""Build XECTool's single-file Windows executable.

Usage:
    python scripts/build-release.py --dotnet "C:\\Program Files\\dotnet\\dotnet.exe"

Requirements:
    * Windows x64
    * .NET 8 SDK (must include/restore win-x64 runtime packs for self-contained publish)
    * Python 3.10+
"""
from __future__ import annotations

import argparse
import hashlib
import os
import pathlib
import shutil
import subprocess
import sys
import zipfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
APP_SRC = ROOT / "app"
MAIN_PROJ = APP_SRC / "VioletToolBox" / "SmartTool.csproj"
BUILD_OUT = APP_SRC / "VioletToolBox" / "bin" / "Release" / "net8.0-windows" / "win-x64"
RUNTIME_EXTRA = ROOT / "runtime"
LAUNCHER_SRC = ROOT / "launcher"
LAUNCHER_PROJ = LAUNCHER_SRC / "XECToolLauncher.csproj"
PAYLOAD = LAUNCHER_SRC / "payload" / "XECToolPayload.zip"
STAGE = ROOT / ".build" / "stage" / "app"
DIST = ROOT / "dist"
OUT_EXE = DIST / "XECTool.exe"

REQUIRED_RUNTIME = [
    "XECToolApp.exe",
    "XECToolApp.dll",
    "XECToolApp.runtimeconfig.json",
    "exe/mtk/antumbra.exe",
    "exe/mtk/mtkclient/python/python.exe",
    "exe/mtk/mtkclient_assets/OPLUS_DA_mt6991.bin",
    "exe/mtk/mtkclient_assets/OPLUS_mt6991.auth",
    "exe/mtk/mtkclient_assets/MT6991_preloader.bin",
    "platform-tools/adb.exe",
    "platform-tools/fastboot.exe",
    "bin/7z.exe",
]


def run(cmd: list[str], *, cwd: pathlib.Path | None = None, timeout: int | None = None) -> None:
    print("+ " + " ".join(str(x) for x in cmd), flush=True)
    env = os.environ.copy()
    env.setdefault("DOTNET_CLI_TELEMETRY_OPTOUT", "1")
    env.setdefault("DOTNET_NOLOGO", "1")
    env.setdefault("UseSharedCompilation", "false")
    result = subprocess.run(cmd, cwd=str(cwd or ROOT), env=env, timeout=timeout)
    if result.returncode != 0:
        raise SystemExit(f"Command failed (exit {result.returncode}): {' '.join(cmd)}")


def sha256_file(path: pathlib.Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def copy_build_output() -> None:
    if STAGE.exists():
        shutil.rmtree(STAGE)
    STAGE.parent.mkdir(parents=True, exist_ok=True)

    def ignore_build(dirpath, names):
        rel = pathlib.Path(dirpath).relative_to(BUILD_OUT)
        ignored = set()
        for n in names:
            if rel == pathlib.Path("."):
                if n.startswith("VioletToolBox") or n == "tmp" or n.lower().endswith(".pdb"):
                    ignored.add(n)
            if n.lower().endswith(".pdb"):
                ignored.add(n)
        return ignored

    shutil.copytree(BUILD_OUT, STAGE, dirs_exist_ok=True, ignore=ignore_build)
    if not RUNTIME_EXTRA.is_dir():
        raise SystemExit("runtime/ directory missing")
    shutil.copytree(RUNTIME_EXTRA, STAGE, dirs_exist_ok=True)

    missing = [r for r in REQUIRED_RUNTIME if not (STAGE / r).exists()]
    if missing:
        raise SystemExit("Missing required runtime files: " + ", ".join(missing))
    for stale in ("VioletToolBox.exe", "VioletToolBox.dll", "tmp"):
        if (STAGE / stale).exists():
            raise SystemExit("Stale/unwanted runtime artifact: " + stale)


def make_payload() -> tuple[int, int]:
    PAYLOAD.parent.mkdir(parents=True, exist_ok=True)
    tmp = PAYLOAD.with_suffix(".zip.tmp")
    files = sorted(p for p in STAGE.rglob("*") if p.is_file())
    total = sum(p.stat().st_size for p in files)
    with zipfile.ZipFile(tmp, "w", zipfile.ZIP_DEFLATED, compresslevel=6, allowZip64=True) as zf:
        for p in files:
            zf.write(p, p.relative_to(STAGE).as_posix())
    os.replace(tmp, PAYLOAD)
    return len(files), total


def main() -> int:
    parser = argparse.ArgumentParser(description="Build XECTool single-file exe")
    parser.add_argument("--dotnet", default=os.environ.get("DOTNET_EXE", "dotnet"), help="path to dotnet.exe")
    parser.add_argument("--skip-app-build", action="store_true", help="reuse existing app build output")
    args = parser.parse_args()
    dotnet = args.dotnet
    if not pathlib.Path(dotnet).exists() and shutil.which(dotnet) is None:
        raise SystemExit(f"dotnet not found: {dotnet}")

    if not args.skip_app_build:
        run([dotnet, "build", str(MAIN_PROJ), "-c", "Release", "--nologo"])

    print("Staging runtime + payload...", flush=True)
    copy_build_output()
    count, raw = make_payload()
    print(f"Payload: {PAYLOAD} entries={count} raw={raw/1048576:.1f} MiB zip={PAYLOAD.stat().st_size/1048576:.1f} MiB sha256={sha256_file(PAYLOAD)}", flush=True)

    DIST.mkdir(parents=True, exist_ok=True)
    if OUT_EXE.exists():
        OUT_EXE.unlink()
    run([
        dotnet, "publish", str(LAUNCHER_PROJ), "-c", "Release", "-r", "win-x64",
        "--self-contained", "true", "-p:PublishSingleFile=true", "-p:DebugType=None",
        "-p:DebugSymbols=false", "-o", str(DIST), "--nologo",
    ])

    if not OUT_EXE.exists():
        raise SystemExit("dist/XECTool.exe was not produced")
    print(f"BUILT: {OUT_EXE}")
    print(f"SIZE:  {OUT_EXE.stat().st_size}")
    print(f"SHA256: {sha256_file(OUT_EXE)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
