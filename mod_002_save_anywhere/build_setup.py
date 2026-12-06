"""Build the standalone Windows setup from the verified original game DLL."""

import argparse
import gzip
from pathlib import Path
import re
import struct
import subprocess
import tempfile
import os

import save_anywhere


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("original", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--build-dir", required=True, type=Path)
    args = parser.parse_args()
    original = args.original.read_bytes()
    patched = save_anywhere.patched_assembly(original)

    # Encode only changed ranges plus the sections appended by the patch.
    difference = bytes(before != after for before, after in zip(original, patched))
    ranges = [(match.start(), match.end()) for match in re.finditer(rb"\x01+", difference)]
    ranges.append((len(original), len(patched)))
    patch = bytearray(struct.pack("<II", len(patched), len(ranges)))
    for start, end in ranges:
        patch.extend(struct.pack("<II", start, end - start))
        patch.extend(patched[start:end])
    source = Path(__file__).resolve().with_name("Setup.cs")
    args.build_dir.mkdir(parents=True, exist_ok=True)
    output = args.output.resolve()
    with tempfile.TemporaryDirectory(dir=args.build_dir.resolve()) as temp:
        work = Path(temp)
        (work / "patch.gz").write_bytes(gzip.compress(patch, mtime=0))
        (work / "Release.cs").write_text(
            "internal static class Release {\n"
            f'    internal const string Original = "{save_anywhere.ORIGINAL}";\n'
            f'    internal const string Patched = "{save_anywhere.MODDED}";\n'
            f'    internal const string Previous = "{save_anywhere.PREVIOUS_MODDED}";\n'
            f'    internal const string V31 = "{save_anywhere.MODDED_V31}";\n'
            f'    internal const string V32 = "{save_anywhere.MODDED_V32}";\n'
            f'    internal const string V33 = "{save_anywhere.MODDED_V33}";\n'
            "}\n",
            encoding="utf-8",
        )
        compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        subprocess.run([str(compiler), "/nologo", "/target:winexe", "/platform:anycpu",
                        "/optimize+", "/codepage:65001", f"/out:{output}",
                        f"/win32manifest:{source.with_suffix('.manifest')}",
                        "/resource:patch.gz,patch", "/reference:System.Windows.Forms.dll",
                        "/reference:System.Drawing.dll", str(source), "Release.cs"],
                       cwd=work, check=True)


if __name__ == "__main__":
    main()

