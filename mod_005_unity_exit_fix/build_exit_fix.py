"""Stage a Unity teardown null-state guard for Annihilated build 26845264."""

import argparse
import hashlib
from pathlib import Path
from struct import pack, pack_into, unpack_from


ORIGINAL_SHA256 = "eea205beca44a252e1751e57ec5a1f866eee2a9b4066263e5089bde7d70c7350"
FAULT_RVA = 0x5976C3
EPILOGUE_RVA = 0x598068
ORIGINAL_INSTRUCTIONS = bytes.fromhex("41 8b 88 c8 01 00 00 49 8d 98 80 00 00 00")
DEACTIVATE_RVA = 0xA497A2
DEACTIVATE_RETURN_RVA = 0xA497CD
DEACTIVATE_INSTRUCTIONS = bytes.fromhex("80 b8 5e 02 00 00 00 75 22")
# The leaf helper leaves ZF set on a null state. MOV and LEA preserve those flags.
GUARD = bytes.fromhex(
    "4d 85 c0 74 0e "        # test r8, r8; je ret
    "41 8b 88 c8 01 00 00 "  # mov ecx, [r8+0x1c8]
    "49 8d 80 80 00 00 00 "  # lea rax, [r8+0x80]
    "c3"
)
DEACTIVATE_GUARD = bytes.fromhex(
    "48 85 c0 75 03 "        # test rax, rax; jne compare the original flag
    "3c 01 c3 "              # null: set ZF=0 to use the existing handled return
    "80 b8 5e 02 00 00 00 "  # original cmp byte ptr [rax+0x25e], 0
    "c3"
)


def align(value, boundary):
    return (value + boundary - 1) & -boundary


def branch(opcode, start, target):
    return opcode + pack("<i", target - start - len(opcode) - 4)


def site_code(site, guard, epilogue):
    call = branch(b"\xe8", site, guard)
    skip = branch(b"\x0f\x84", site + len(call), epilogue)
    return call + skip + bytes.fromhex("48 89 c3")  # mov rbx, rax


def deactivate_site_code(site, guard, handled_return):
    call = branch(b"\xe8", site, guard)
    distance = handled_return - (site + len(call) + 2)
    return call + b"\x75" + pack("<b", distance) + b"\x90\x90"


def patch(original):
    if hashlib.sha256(original).hexdigest() != ORIGINAL_SHA256:
        raise ValueError("Unsupported UnityPlayer.dll SHA-256.")
    image = bytearray(original)
    pe, = unpack_from("<I", image, 0x3C)
    optional = pe + 24
    count, = unpack_from("<H", image, pe + 6)
    optional_size, = unpack_from("<H", image, pe + 20)
    sections = optional + optional_size
    section_header = sections + count * 40
    section_alignment, file_alignment = unpack_from("<II", image, optional + 32)
    code_size, = unpack_from("<I", image, optional + 4)
    text_rva, _, text_raw = unpack_from("<III", image, sections + 12)
    cert_entry = optional + 112 + 4 * 8
    cert_start, cert_size = unpack_from("<II", image, cert_entry)
    last_size, last_rva, last_raw_size, last_raw = unpack_from("<IIII", image, section_header - 32)
    if (section_header + 40 > text_raw or any(image[section_header:section_header + 40])
            or cert_start != last_raw + last_raw_size or cert_start + cert_size != len(image)):
        raise ValueError("Unexpected PE layout.")
    site_offset = text_raw + FAULT_RVA - text_rva
    before = image[site_offset:site_offset + len(ORIGINAL_INSTRUCTIONS)]
    if before != ORIGINAL_INSTRUCTIONS:
        raise ValueError("Unexpected Unity teardown instructions.")
    deactivate_offset = text_raw + DEACTIVATE_RVA - text_rva
    if image[deactivate_offset:deactivate_offset + len(DEACTIVATE_INSTRUCTIONS)] != DEACTIVATE_INSTRUCTIONS:
        raise ValueError("Unexpected Unity window deactivation instructions.")

    guard_rva = align(last_rva + max(last_size, last_raw_size), section_alignment)
    payload = GUARD + DEACTIVATE_GUARD
    guard_raw_size = align(len(payload), file_alignment)
    image[site_offset:site_offset + len(before)] = site_code(FAULT_RVA, guard_rva, EPILOGUE_RVA)
    image[deactivate_offset:deactivate_offset + len(DEACTIVATE_INSTRUCTIONS)] = deactivate_site_code(
        DEACTIVATE_RVA, guard_rva + len(GUARD), DEACTIVATE_RETURN_RVA)
    # The generated copy is unsigned. The source file and its signature stay intact.
    del image[cert_start:]
    pack_into("<II", image, cert_entry, 0, 0)
    pack_into("<I", image, optional + 64, 0)
    pack_into("<8s6I2HI", image, section_header, b".quitfix", len(payload), guard_rva,
              guard_raw_size, cert_start, 0, 0, 0, 0, 0x60000020)
    pack_into("<H", image, pe + 6, count + 1)
    pack_into("<I", image, optional + 4, code_size + guard_raw_size)
    pack_into("<I", image, optional + 56, align(guard_rva + len(payload), section_alignment))
    image.extend(payload)
    image.extend(bytes(guard_raw_size - len(payload)))
    return image


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("unity_player", type=Path)
    args = parser.parse_args()
    output = Path(__file__).resolve().with_name("UnityPlayer.exit-fix-v2.staged.dll")
    patched = patch(args.unity_player.read_bytes())
    with output.open("xb") as stream:
        stream.write(patched)
    print(output)
    print(hashlib.sha256(patched).hexdigest())


if __name__ == "__main__":
    main()
