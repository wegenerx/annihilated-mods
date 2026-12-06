"""Build the native module variants from the verified Steam originals."""
import argparse
import shutil
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "mod_002_save_anywhere"))
from save_anywhere import PATCHES, check_image, patched_assembly, sha256
from map_save import SAVE_HOOKS
from treasure import ORIGINAL_CALL, TREASURE_CALL

UNITY_HASHES = (
    "eea205beca44a252e1751e57ec5a1f866eee2a9b4066263e5089bde7d70c7350",
    "4d3eac7ce939c5abb4f9e3047488d5e187a8f0520d157c47445abbf5b61fa706",
)


def restore_ranges(image, original, ranges):
    result = bytearray(image)
    for offset, length in ranges:
        result[offset:offset + length] = original[offset:offset + length]
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("original", type=Path)
    parser.add_argument("unity_original", type=Path)
    parser.add_argument("unity_patched", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()

    original = args.original.read_bytes()
    combined = patched_assembly(original)
    save_ranges = [(offset, len(bytes.fromhex(before))) for offset, before, _ in PATCHES]
    save_ranges.extend((rva - 0xE00, len(bytes.fromhex(before))) for rva, before, _, _ in SAVE_HOOKS)
    treasure_range = [(TREASURE_CALL - 0xE00, len(bytes.fromhex(ORIGINAL_CALL)))]
    if any(a < b + count and b < a + length for a, length in save_ranges for b, count in treasure_range):
        raise ValueError("Native modules have overlapping call sites.")

    variants = (
        original,
        restore_ranges(combined, original, treasure_range),
        restore_ranges(combined, original, save_ranges),
        combined,
    )
    args.output.mkdir(parents=True, exist_ok=True)
    for state, image in enumerate(variants):
        path = args.output / f"game-{state}.dll"
        path.write_bytes(image)
        check_image(path)
        print(path.name, sha256(image))
    for state, source in enumerate((args.unity_original, args.unity_patched)):
        if sha256(source.read_bytes()) != UNITY_HASHES[state]:
            raise ValueError(f"Unexpected UnityPlayer.dll variant: {source}")
        path = args.output / f"unity-{state}.dll"
        shutil.copyfile(source, path)
        check_image(path)
        print(path.name, UNITY_HASHES[state])


if __name__ == "__main__":
    main()
