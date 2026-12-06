"""Install or restore the Annihilated native save-menu patch."""

import argparse
import ctypes
from ctypes import wintypes
import hashlib
import msvcrt
import os
from pathlib import Path
import subprocess
import tempfile

from map_save import patch_map_save


GAME_DIR = Path(r"E:\SteamLibrary\steamapps\common\Annihilated")
ORIGINAL = "ab27faa27abf2ae18431c1586662c0b4720f7f59daceaf6399b6b5bb9f2c8e39"
PREVIOUS_MODDED = "8fbeb36bf3d2b7036c55e1319295f706cf5a4202227509d3858aa52e9bd65418"
MODDED_V31 = "0a7b7895a13a52a5246ae7a5c3018f0682f23e50b458a48e1a75da20f4b7e113"
MODDED_V32 = "8c3fe4891351bb40bf6852b11212f360a9983d40d86cc498f489f0c537daaa90"
MODDED_V33 = "c98771dbc84fb98aa7709cfaa3a0759d34abd99fea94056e00154db42a4bb402"
MODDED = "582fcc701c697362e7c70ed076054c45b4e1234681c7155201cc4ae9e67972e2"
PATCHES = (
    # ApplyAvailability: enable Save without altering the separate Load decision.
    (0x69D5C5, "45 84 ff 74 0b 40 84 f6 75 06 40 80 f7 01 eb 03 40 32 ff",
     "40 b7 01 " + "90 " * 16),
    # ThrowIfGameSaveBlocked: jump to the normal return after both explicit gates.
    (0xB211AD, "0f 85 07 01 00 00", "e9 22 00 00 00 90"),
)


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def patched_assembly(original):
    if sha256(original) != ORIGINAL:
        raise ValueError("Unsupported GameAssembly.dll build.")
    result = bytearray(original)
    for offset, before_hex, after_hex in PATCHES:
        before, after = bytes.fromhex(before_hex), bytes.fromhex(after_hex)
        end = offset + len(before)
        if len(after) != len(before) or result[offset:end] != before:
            raise ValueError(f"Unexpected patch bytes at 0x{offset:X}.")
        result[offset:end] = after
    patch_map_save(result)
    if sha256(result) != MODDED:
        raise ValueError("Patched DLL failed verification.")
    return result


def check_game_closed():
    powershell = Path(os.environ["SystemRoot"]) / "System32/WindowsPowerShell/v1.0/powershell.exe"
    result = subprocess.run(
        [str(powershell), "-NoProfile", "-NonInteractive", "-Command",
         "$ErrorActionPreference = 'Stop'; [Diagnostics.Process]::GetProcessesByName('Annihilated').Length"],
        check=True, capture_output=True,
    )
    if int(result.stdout.strip()):
        raise ValueError("Close Annihilated normally before changing the DLL.")


def check_image(path):
    """Ask Windows to validate the staged DLL without executing it."""
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    create_mapping = kernel.CreateFileMappingW
    create_mapping.argtypes = (
        wintypes.HANDLE, wintypes.LPVOID, wintypes.DWORD,
        wintypes.DWORD, wintypes.DWORD, wintypes.LPCWSTR,
    )
    create_mapping.restype = wintypes.HANDLE
    close = kernel.CloseHandle
    close.argtypes = (wintypes.HANDLE,)
    close.restype = wintypes.BOOL
    with path.open("rb") as stream:
        readonly_image = 0x11000002  # SEC_IMAGE_NO_EXECUTE | PAGE_READONLY
        mapping = create_mapping(msvcrt.get_osfhandle(stream.fileno()), None,
                                 readonly_image, 0, 0, None)
        if not mapping:
            raise ValueError(f"Windows rejected the staged DLL: {ctypes.WinError(ctypes.get_last_error())}")
        close(mapping)


def atomic_write(path, data, expected_hash=None):
    fd, filename = tempfile.mkstemp(prefix=path.name + ".", suffix=".tmp", dir=path.parent)
    pending = Path(filename)
    try:
        with os.fdopen(fd, "wb") as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        if expected_hash is not None:
            check_image(pending)
            check_game_closed()
            if sha256(path.read_bytes()) != expected_hash:
                raise ValueError("The game DLL changed while preparing the replacement.")
            os.replace(pending, path)
        else:
            # On Windows rename fails if the destination already exists.
            os.rename(pending, path)
    finally:
        pending.unlink(missing_ok=True)


def run(action, game_dir):
    if not (game_dir / "Annihilated.exe").is_file():
        raise ValueError("Annihilated.exe was not found in the selected game folder.")
    dll = game_dir / "GameAssembly.dll"
    backup = dll.with_name("GameAssembly.dll.save-anywhere.original.26845264")
    current = dll.read_bytes()
    current_hash = sha256(current)
    state = {
        ORIGINAL: "original",
        PREVIOUS_MODDED: "modded v3.0",
        MODDED_V31: "modded v3.1",
        MODDED_V32: "modded v3.2",
        MODDED_V33: "modded v3.3",
        MODDED: "modded v3.4",
    }.get(current_hash, "unsupported")
    if action == "status":
        print(f"DLL: {state}, SHA256 {current_hash}")
        return
    if state == "unsupported":
        raise ValueError(f"Unsupported GameAssembly.dll SHA256 {current_hash}.")
    if action == "restore" and state == "original":
        print("Original DLL is already active.")
        return
    check_game_closed()
    if backup.exists():
        original = backup.read_bytes()
        if sha256(original) != ORIGINAL:
            raise ValueError("The existing backup failed SHA256 verification.")
    elif state == "original":
        original = current
        atomic_write(backup, original)
    else:
        raise ValueError(f"The original DLL backup is missing: {backup}")

    if action == "install" and current_hash != MODDED:
        atomic_write(dll, patched_assembly(original), current_hash)
    elif action == "restore":
        atomic_write(dll, original, current_hash)
    expected = MODDED if action == "install" else ORIGINAL
    if sha256(dll.read_bytes()) != expected:
        raise ValueError("Final DLL failed SHA256 verification.")
    print("Save Anywhere installed." if action == "install" else "Original DLL restored.")
    print(f"Backup: {backup}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("install", "restore", "status"))
    parser.add_argument("--game-dir", type=Path, default=GAME_DIR)
    args = parser.parse_args()
    try:
        run(args.action, args.game_dir.resolve())
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"Error: {error}\n")
