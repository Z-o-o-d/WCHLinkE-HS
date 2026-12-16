param(
    [string]$Exam = "$env:USERPROFILE\Documents\EVT\CH32V307EVT\EXAM",
    [string]$Gcc = 'C:\MounRiver\MounRiver_Studio3\resources\app\resources\win32\components\WCH\Toolchain\RISC-V Embedded GCC12\bin\riscv-wch-elf-'
)
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot 'src')
$lock=$null
try {
    New-Item -ItemType Directory -Force ../build/firmware,../../dist | Out-Null
    $build=Join-Path $PSScriptRoot 'build/firmware'
    $lock=[IO.File]::Open("$build/build.lock",'OpenOrCreate','ReadWrite','None')
    $counter=Join-Path $PSScriptRoot 'VERSION'
    $last=[IO.File]::ReadAllText($counter).Trim()
    if ($last -eq 'initial') {
        $version='2.0.0'
    } elseif ($last -match '^2\.0\.(0|[1-9][0-9]*)$') {
        $version='2.0.' + ([long]$Matches[1] + 1)
    } else { throw "Invalid firmware version: $last" }
    Write-Host "Building LinkE-HS v$version"
    Set-Content -LiteralPath "$build/firmware_version.h" -Value ('#define LINKE_VERSION "'+$version+'"') -Encoding ascii
    $opts=@('-march=rv32imac_zicsr','-mabi=ilp32','-msmall-data-limit=0','-mno-relax','-Os','-Wall','-Wextra','-Werror','-ffunction-sections','-fdata-sections','-nostartfiles','-DHSE_VALUE=12000000','-I.',"-I$Exam\SRC\Core","-I$Exam\SRC\Peripheral\inc","-I$Exam\USB\USBHS\DEVICE\CH372Device\User")
    & ($Gcc+'gcc.exe') @opts -I../build/firmware start.S board.c control.c "$Exam\SRC\Peripheral\src\ch32v30x_flash.c" dap.c dtm.c sdi.c rvswd.c cdc.c usb.c -Icmsis cmsis/DAP.c cmsis/SW_DP.c cmsis/JTAG_DP.c -T app.ld '-Wl,--gc-sections,-Map=../build/firmware/app.map' -o ../build/firmware/app.elf
    if ($LASTEXITCODE) {throw 'Compiler failed'}
    & ($Gcc+'size.exe') ../build/firmware/app.elf
    if ($LASTEXITCODE) {throw 'size failed'}
    & ($Gcc+'objcopy.exe') -O binary ../build/firmware/app.elf ../build/firmware/app.bin
    if ($LASTEXITCODE) {throw 'objcopy failed'}
    $bin=[IO.File]::ReadAllBytes("$PSScriptRoot\build\firmware\app.bin")
    if ($bin.Length -gt 112KB -or $bin[0] -ne 0x6f -or [BitConverter]::ToUInt32($bin,56) -ne 0x2000 -or [BitConverter]::ToUInt32($bin,80) -ne 0x12345678 -or [BitConverter]::ToUInt32($bin,84) -ne 0x39373533) {throw 'Invalid WCH IAP header'}
    if (![Text.Encoding]::ASCII.GetString($bin).Contains("LinkE-HS v$version | Docs: ")) {throw 'Missing USB firmware version'}
    Copy-Item ../../Openocd/linke.cfg,../../Openocd/swd.cfg,../../Openocd/wch-sdi.cfg,../../Openocd/arm-id.cfg,../../Openocd/wch-id.cfg ../../dist
    [IO.File]::WriteAllText("$build/VERSION.next", "$version`n", [Text.Encoding]::ASCII)
    Copy-Item ../build/firmware/app.bin ../../dist/LinkE-HS.bin
    [IO.File]::Replace("$build/VERSION.next",$counter,"$build/VERSION.previous")
    Get-FileHash ../../dist/LinkE-HS.bin | Format-List
} finally {
    if ($lock) { $lock.Dispose() }
    Pop-Location
}
