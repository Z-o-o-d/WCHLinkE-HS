param(
    [string]$Exam = "$PSScriptRoot\vendor\CH32V307\EXAM",
    [string]$Gcc = 'C:\MounRiver\MounRiver_Studio3\resources\app\resources\win32\components\WCH\Toolchain\RISC-V Embedded GCC12\bin\riscv-wch-elf-',
    [ValidateSet('LinkE','LinkW')][string]$Board = 'LinkE',
    [string]$FactoryDir, [switch]$AppOnly,
    [string]$LinkWSdk = "$PSScriptRoot/vendor/CH32V208"
)
$ErrorActionPreference='Stop'
if ($FactoryDir) {$FactoryDir=(Resolve-Path -LiteralPath $FactoryDir).Path}
if ($Board -eq 'LinkW') {
    & "$PSScriptRoot/linkw/build.ps1" -Sdk $LinkWSdk -Gcc $Gcc -FactoryDir $FactoryDir -AppOnly:$AppOnly
    return
}
Push-Location (Join-Path $PSScriptRoot 'src')
$lock=$null
try {
    New-Item -ItemType Directory -Force ../build/firmware,../../dist | Out-Null
    $build=Join-Path $PSScriptRoot 'build/firmware'
    $lock=[IO.File]::Open("$build/build.lock",'OpenOrCreate','ReadWrite','None')
    $counter=Join-Path $PSScriptRoot 'VERSION'
    if ($env:GITHUB_ACTIONS -eq 'true') {
        $version=$env:PROBE_VERSION
        if ($version -cnotmatch '^2\.1\.(0|[1-9][0-9]*)$') {throw 'Missing or invalid PROBE_VERSION'}
        $label="v$version"
    } else {
        $now=[TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTime]::UtcNow,'China Standard Time')
        $version='local'+$now.ToString('yyyyMMddHHmmss',[Globalization.CultureInfo]::InvariantCulture)
        $label=$version
    }
    Write-Host "Building LinkE-HS $label"
    Set-Content -LiteralPath "$build/firmware_version.h" -Value @(
        '#define LINKE_VERSION "'+$version+'"'
        '#define LINKE_LABEL "'+$label+'"'
    ) -Encoding ascii
    $opts=@('-march=rv32imac_zicsr','-mabi=ilp32','-msmall-data-limit=0','-mno-relax','-Os','-Wall','-Wextra','-Werror','-ffunction-sections','-fdata-sections','-nostartfiles','-DHSE_VALUE=12000000','-I.',"-I$Exam\SRC\Core","-I$Exam\SRC\Peripheral\inc","-I$Exam\USB\USBHS\DEVICE\CH372Device\User")
    & ($Gcc+'gcc.exe') @opts -I../build/firmware start.S board.c control.c "$Exam\SRC\Peripheral\src\ch32v30x_flash.c" dap.c dtm.c sdi.c rvswd.c cdc.c usb.c -Icmsis cmsis/DAP.c cmsis/SW_DP.c cmsis/JTAG_DP.c -T app.ld '-Wl,--gc-sections,-Map=../build/firmware/app.map' -o ../build/firmware/app.elf
    if ($LASTEXITCODE) {throw 'Compiler failed'}
    & ($Gcc+'size.exe') ../build/firmware/app.elf
    if ($LASTEXITCODE) {throw 'size failed'}
    & ($Gcc+'objcopy.exe') -O binary ../build/firmware/app.elf ../build/firmware/app.bin
    if ($LASTEXITCODE) {throw 'objcopy failed'}
    $bin=[IO.File]::ReadAllBytes("$PSScriptRoot\build\firmware\app.bin")
    if ($bin.Length -gt 112KB -or $bin[0] -ne 0x6f -or [BitConverter]::ToUInt32($bin,56) -ne 0x2000 -or [BitConverter]::ToUInt32($bin,80) -ne 0x12345678 -or [BitConverter]::ToUInt32($bin,84) -ne 0x39373533) {throw 'Invalid WCH IAP header'}
    if (![Text.Encoding]::ASCII.GetString($bin).Contains("LinkE-HS $label | Docs: ")) {throw 'Missing USB firmware version'}
    Copy-Item ../../Openocd/linke.cfg,../../Openocd/swd.cfg,../../Openocd/wch-sdi.cfg,../../Openocd/arm-id.cfg,../../Openocd/wch-id.cfg ../../dist
    [IO.File]::WriteAllText("$build/VERSION.next", "$version`n", [Text.Encoding]::ASCII)
    if (!$AppOnly) {
        $argsHex=@()
        if ($FactoryDir) {$argsHex=@('--factory',$FactoryDir)}
        & python "$PSScriptRoot/isp_hex.py" LinkE ../build/firmware/app.bin ../../dist @argsHex
        if ($LASTEXITCODE) {throw 'LinkE WCHISPStudio HEX generation failed'}
    }
    Copy-Item ../build/firmware/app.bin ../../dist/LinkE-HS.bin
    [IO.File]::Replace("$build/VERSION.next",$counter,"$build/VERSION.previous")
    Get-FileHash ../../dist/LinkE-HS.bin | Format-List
} finally {
    if ($lock) { $lock.Dispose() }
    Pop-Location
}
