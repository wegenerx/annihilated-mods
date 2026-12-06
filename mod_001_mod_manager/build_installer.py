"""Build the single-file installer from one complete manager build and an official loader ZIP."""
import argparse
import hashlib
import os
from pathlib import Path
import re
import struct
import subprocess
from zipfile import ZIP_DEFLATED, ZipFile

SOURCE = Path(__file__).resolve().parent
MANAGER = "Annihilated.ModManager.dll"


def digest(data):
    return hashlib.sha256(data).hexdigest().upper()


def delta(base, result):
    different = bytes(first != second for first, second in zip(base, result))
    ranges = [(match.start(), match.end()) for match in re.finditer(rb"\x01+", different)]
    if len(result) > len(base):
        ranges.append((len(base), len(result)))
    return struct.pack("<II", len(result), len(ranges)) + b"".join(
        struct.pack("<II", start, end - start) + result[start:end] for start, end in ranges
    )


def create_payload(args, destination):
    build = args.managed_build
    modules = build / "modules"
    expected_native = re.findall(r'"([A-F0-9]{64})"', (SOURCE / "ModuleCatalog.cs").read_text(encoding="utf-8"))
    stock = (modules / "game-0.dll").read_bytes()
    save = (modules / "game-1.dll").read_bytes()
    if [digest(stock), digest(save)] != expected_native[:2]:
        raise ValueError("Save module variants differ from the manager catalog.")
    with ZipFile(destination, "w", ZIP_DEFLATED, compresslevel=9) as archive:
        archive.writestr("delta/game-1", delta(stock, save))
        for name in (MANAGER, "ApplyModules.exe"):
            archive.write(build / name, "managed/" + name)
        with ZipFile(args.loader_zip) as loader:
            if loader.testzip() is not None:
                raise ValueError("Loader ZIP failed CRC verification.")
            for name in loader.namelist():
                if name.endswith("/"):
                    continue
                if name in ("winhttp.dll", ".doorstop_version", "doorstop_config.ini") or name.startswith(
                    ("BepInEx/core/", "dotnet/")
                ):
                    archive.writestr("loader/" + name, loader.read(name))
            for name in ("winhttp.dll", "doorstop_config.ini", "BepInEx/core/BepInEx.Unity.IL2CPP.dll", "dotnet/coreclr.dll"):
                archive.getinfo("loader/" + name)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("managed_build", type=Path)
    parser.add_argument("loader_zip", type=Path, help="Official BepInEx win-x64 IL2CPP ZIP")
    parser.add_argument("output", type=Path)
    parser.add_argument("--build-dir", type=Path, required=True)
    parser.add_argument("--steam-build", required=True)
    parser.add_argument("--loader-sha256", required=True, help="Expected SHA-256 of the official loader ZIP")
    args = parser.parse_args()
    if not args.steam_build.isdecimal() or digest(args.loader_zip.read_bytes()) != args.loader_sha256.upper():
        parser.error("Invalid Steam build or unexpected loader ZIP hash.")
    version = re.search(r'\[BepInPlugin\([^,\n]+,\s*"[^"]+",\s*"([\d.]+)"\)\]', (SOURCE / "Plugin.cs").read_text(encoding="utf-8"))[1]
    work = args.build_dir.resolve()
    work.mkdir(parents=True, exist_ok=True)
    payload = work / "payload.zip"
    create_payload(args, payload)
    release = work / "InstallerRelease.cs"
    release.write_text(
        "internal static class InstallerRelease {\n"
        f'    internal const string Version = "{version}";\n'
        f'    internal const string SteamBuild = "{args.steam_build}";\n'
        "}\n", encoding="utf-8",
    )
    compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    subprocess.run([
        str(compiler), "/nologo", "/target:winexe", "/platform:x64", "/optimize+", "/codepage:65001",
        "/reference:System.Windows.Forms.dll", "/reference:System.Drawing.dll",
        "/reference:System.IO.Compression.dll", f"/resource:{payload},payload",
        f"/resource:{SOURCE / 'InstallerCompatibility.tsv'},compatibility",
        f"/out:{args.output.resolve()}", str(release),
        str(SOURCE / "ModuleCatalog.cs"), str(args.managed_build.resolve() / "ModuleFingerprints.cs"),
        str(SOURCE / "Installer.cs"), str(SOURCE / "InstallerPackage.cs"),
    ], check=True)


if __name__ == "__main__":
    main()
