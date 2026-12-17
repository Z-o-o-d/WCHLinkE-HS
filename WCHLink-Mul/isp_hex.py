"""Build a WCHISPStudio code-flash HEX from a verified factory IAP and our application."""
import argparse
import hashlib
import os
import struct
import tempfile
from pathlib import Path

BOOT = 0x2000
CONFIG = 0x1E000
# Pinned SHA-256 of the first 8 KiB. Do not mix LinkE and LinkW loaders.
BOARDS = {
    "LinkW": ("CH32V208", "LinkW-BLE", "b329938be7c91d0bd30fe5cd1a685e3ba5b45da38e10196fb695e06dad5bdb93"),
    "LinkE": ("CH32V305", "LinkE-HS", "e9153594705b1f6af8d66fbb222746648fcdb4fa6d91808c0116ea53b3f3e0e9"),
}


def assemble(board, factory, app):
    chip, name, expected = BOARDS[board]
    full = (factory / f"WCH-{board}-APP-IAP.bin").read_bytes()
    stock = (factory / f"FIRMWARE_{chip}.bin").read_bytes()
    if len(stock) < 1028 or full[BOOT:] != stock:
        raise ValueError("WCH factory APP-IAP and online application do not match")
    loader = full[:BOOT]
    if hashlib.sha256(loader).hexdigest() != expected:
        raise ValueError(f"Unrecognized {board} factory bootloader")
    if not (1028 <= len(app) <= CONFIG - BOOT) or app[0] != 0x6F:
        raise ValueError("Invalid application length or entry")
    if struct.unpack_from("<I", app, 56)[0] != BOOT or struct.unpack_from("<II", app, 80) != (0x12345678, 0x39373533):
        raise ValueError("Missing WCH application address or marker")
    if (name+" ").encode("ascii") not in app:
        raise ValueError("Wrong application board")
    if board == "LinkW" and (struct.unpack_from("<I", app, 1024)[0] != BOOT or b"LWZ1" not in app):
        raise ValueError("Expected a complete packed LinkW application")
    return loader + app


def record(kind, offset, payload=b""):
    raw = struct.pack(">BHB", len(payload), offset, kind) + payload
    return b":" + (raw + bytes([-sum(raw) & 255])).hex().upper().encode("ascii") + b"\r\n"


def ihex(image):
    # WCH RISC-V code flash uses the zero-based address from the vendor linker script.
    for pos in range(0, len(image), 16):
        if pos % 65536 == 0:
            yield record(4, 0, struct.pack(">H", pos >> 16))
        yield record(0, pos & 65535, image[pos:pos+16])
    yield record(1, 0)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("board", choices=BOARDS)
    p.add_argument("app", type=Path)
    p.add_argument("out", type=Path)
    p.add_argument("--factory", type=Path)
    args = p.parse_args()
    factory = args.factory or Path(__file__).resolve().parents[1] / "dist/WCH/WCH-LinkUtility/Firmware_Link"
    if not args.factory and not factory.is_dir():
        factory = Path("C:/MounRiver/MounRiver_Studio3/resources/app/resources/win32/components/WCH/Others/SWDTool/default/Firmware_Link")
    if not factory.is_dir():
        raise SystemExit("WCH Firmware_Link not found. Specify -FactoryDir or use -AppOnly for an IAP-only build.")
    image = assemble(args.board, factory, args.app.read_bytes())
    chip, name, _ = BOARDS[args.board]
    path = args.out / f"{name}-{chip}-WCHISP.hex"
    with tempfile.NamedTemporaryFile(dir=args.out, suffix=".tmp", delete=False) as out:
        out.writelines(ihex(image))
    os.replace(out.name, path)
    print(f"WCHISPStudio {path} 0x00000000..0x{len(image)-1:08X} ({len(image)} bytes)")


if __name__ == "__main__":
    main()
