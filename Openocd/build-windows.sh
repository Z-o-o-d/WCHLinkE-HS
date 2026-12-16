#!/usr/bin/env bash
# Run from the LinkE-HS root in MSYS2. The source must include Jim Tcl.
set -euo pipefail
src=$(cd "${1:?OpenOCD source directory required}" && pwd)
dest=${2:?Output directory required}
mkdir -p "$dest"
out=$(cd "$dest" && pwd)
root=$PWD
cd "$src"
bash ./bootstrap
./configure --enable-internal-jimtcl --disable-dependency-tracking --disable-werror --enable-ch347 \
    --enable-cmsis-dap --enable-cmsis-dap-v2
make -j"${MAKE_JOBS:-4}"
cp src/openocd.exe COPYING "$out/"
cp -R LICENSES "$out/"
cp -R tcl "$out/scripts"
strip "$out/openocd.exe"

# Follow PE imports recursively. Ship the MinGW runtime, never system DLLs.
bundle_imports() {
    local lib
    while read -r lib; do
        if [[ -f "$MINGW_PREFIX/bin/$lib" && ! -e "$out/$lib" ]]; then
            cp "$MINGW_PREFIX/bin/$lib" "$out/"
            bundle_imports "$out/$lib"
        fi
    done < <(objdump -p "$1" | awk '/DLL Name:/ {print $3}' | tr -d '\r')
}
bundle_imports "$out/openocd.exe"
test -s "$out/libusb-1.0.dll"
# Select the real adapter and register a flash bank on a dummy CPU, without init.
(
    cd "$out"
    export PATH="/usr/bin:/c/Windows/System32"
    ./openocd.exe --version
    ./openocd.exe -f "$root/Openocd/linke.cfg" \
        -c 'jtag newtap hpm cpu -irlen 5' \
        -c 'target create hpm.cpu testee -chain-position hpm.cpu' \
        -c 'flash bank xpi0 hpm_xpi 0x80000000 0x100000 1 1 hpm.cpu 0xF3000000 0x5 0x1000' \
        -c 'echo [adapter name]; shutdown'
    sha256sum openocd.exe *.dll > SHA256SUMS
)
