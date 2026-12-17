"""Pack LinkW extended user flash into a single executable WCH application."""
import lzma
import struct
import sys
import zlib
from pathlib import Path

def pack(prefix, body):
    if not body or len(body) > 320*1024:
        raise ValueError("extended flash range")
    if len(prefix) % 4 or prefix[0] != 0x6f or struct.unpack_from("<I", prefix, 56)[0] != 0x2000:
        raise ValueError("WCH application header")
    if struct.unpack_from("<II", prefix, 80) != (0x12345678, 0x39373533):
        raise ValueError("missing WCH application marker")
    if b"LinkW-BLE " not in prefix[:256] or struct.unpack_from("<I", prefix, 1024)[0] != 0x2000:
        raise ValueError("missing LinkW marker or misplaced vector table")
    data = body + b"\xff" * (-len(body) % 256)
    filters = [dict(id=lzma.FILTER_LZMA1, dict_size=1<<18, lc=0, lp=1, pb=1, preset=9)]
    payload = lzma.compress(data, format=lzma.FORMAT_RAW, filters=filters)
    if lzma.decompress(payload, format=lzma.FORMAT_RAW, filters=filters) != data:
        raise ValueError("LZMA round trip failed")
    header = struct.pack("<4sIIII", b"LWZ1", len(payload), len(data),
                         zlib.crc32(data), zlib.crc32(payload))
    image = prefix + header + struct.pack("<I", zlib.crc32(header)) + payload
    image += b"\xff" * (-len(image) % 8)
    print(f"Prefix {len(prefix)}, extended {len(data)} -> {len(payload)}, total {len(image)} bytes")
    if ((len(image)+3839)//3840)*3840 > 112*1024:
        raise ValueError("image overlaps settings")
    return image

if __name__ == "__main__":
    a, b, out = map(Path, sys.argv[1:])
    out.write_bytes(pack(a.read_bytes(), b.read_bytes()))
