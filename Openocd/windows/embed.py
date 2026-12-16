"""Generate Jim Tcl extensions and OpenOCD's embedded startup scripts."""
import re
import sys
from pathlib import Path

out = Path(sys.argv[1])
startup = bytearray()
for src in map(Path, sys.argv[2:]):
    if src.name == "startup.tcl":
        startup.extend(src.read_bytes().replace(b"\r\n", b"\n"))
        continue
    name = src.stem
    lines = []
    for line in src.read_bytes().split(b"\n"):
        line = re.sub(rb"^[ \t]*#.*$", b"", line)
        line = line.replace(b"\\", b"\\\\").replace(b'"', b'\\"').replace(b"\r", b"")
        lines.append(b'"' + line + b'\\n"')
    if lines and src.read_bytes().endswith(b"\n"):
        lines.pop()
    header = f'''#include <jim.h>
int Jim_{name}Init(Jim_Interp *interp)
{{
    if (Jim_PackageProvide(interp, "{name}", "1.0", JIM_ERRMSG)) return JIM_ERR;
    return Jim_EvalSource(interp, "{src.name}", 1,
'''
    (out / f"_{name}.c").write_bytes(header.encode() + b"\n".join(lines) + b");\n}\n")
with (out / "startup_tcl.inc").open("w", encoding="ascii") as f:
    for i in range(0, len(startup), 16):
        f.write("".join(f"0x{value:02x}," for value in startup[i:i+16]) + "\n")
