param(
    [string]$Exam = "$env:USERPROFILE\Documents\EVT\CH32V307EVT\EXAM",
    [string]$Gcc = 'C:\MounRiver\MounRiver_Studio3\resources\app\resources\win32\components\WCH\Toolchain\RISC-V Embedded GCC12\bin\riscv-wch-elf-'
)
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot 'src')
try {
    New-Item -ItemType Directory -Force ../build/firmware,../../dist | Out-Null
    $opts=@('-march=rv32imac_zicsr','-mabi=ilp32','-msmall-data-limit=0','-mno-relax','-Os','-Wall','-Wextra','-Werror','-ffunction-sections','-fdata-sections','-nostartfiles','-DHSE_VALUE=12000000','-I.',"-I$Exam\SRC\Core","-I$Exam\SRC\Peripheral\inc","-I$Exam\USB\USBHS\DEVICE\CH372Device\User")
    & ($Gcc+'gcc.exe') @opts start.S board.c control.c "$Exam\SRC\Peripheral\src\ch32v30x_flash.c" dap.c dtm.c sdi.c rvswd.c cdc.c usb.c -Icmsis cmsis/DAP.c cmsis/SW_DP.c cmsis/JTAG_DP.c -T app.ld '-Wl,--gc-sections,-Map=../build/firmware/app.map' -o ../build/firmware/app.elf
    if ($LASTEXITCODE) {throw 'Compiler failed'}
    & ($Gcc+'size.exe') ../build/firmware/app.elf
    & ($Gcc+'objcopy.exe') -O binary ../build/firmware/app.elf ../build/firmware/app.bin
    if ($LASTEXITCODE) {throw 'objcopy failed'}
    $bin=[IO.File]::ReadAllBytes("$PSScriptRoot\build\firmware\app.bin")
    if ($bin.Length -gt 112KB -or $bin[0] -ne 0x6f -or [BitConverter]::ToUInt32($bin,56) -ne 0x2000 -or [BitConverter]::ToUInt32($bin,80) -ne 0x12345678 -or [BitConverter]::ToUInt32($bin,84) -ne 0x39373533) {throw 'Invalid WCH IAP header'}
    Copy-Item ../build/firmware/app.bin ../../dist/LinkE-HS.bin
    Copy-Item ../../Openocd/linke.cfg,../../Openocd/swd.cfg,../../Openocd/wch-sdi.cfg,../../Openocd/arm-id.cfg,../../Openocd/wch-id.cfg ../../dist
    Get-FileHash ../../dist/LinkE-HS.bin | Format-List
} finally { Pop-Location }
