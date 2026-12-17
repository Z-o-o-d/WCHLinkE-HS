$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    New-Item -ItemType Directory -Force PCSoftware/build | Out-Null
    $cs="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    & $cs /nologo /codepage:65001 /platform:x86 /out:PCSoftware/build/DetectorTests.exe /reference:dist/LinkE.dll PCSoftware\tests\DetectorTests.cs
    if($LASTEXITCODE){throw 'Detector tests failed to compile'}
    Copy-Item dist/LinkE.dll,dist/chip-id.csv PCSoftware/build
    & ./PCSoftware/build/DetectorTests.exe
    if($LASTEXITCODE){throw 'Detector test failed'}
    $version=(Get-Content WCHLink-Mul/VERSION -Raw).Trim()
    $fw=[Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Resolve-Path dist/LinkE-HS.bin).Path))
    $label=if($version -cmatch '^local\d{14}$'){$version}else{"v$version"}
    if ($label -cnotmatch '^(v2\.1\.(?:0|[1-9][0-9]*)|local\d{14})$' -or !$fw.Contains("LinkE-HS $label | Docs: https://github.com/Z-o-o-d/WCHLinkE-HS")) {
        throw 'Firmware version or USB documentation URL mismatch'
    }
    Write-Host "Firmware $label checked"
    if ($env:GITHUB_ACTIONS -eq 'true' -or (Test-Path dist/LinkW/LinkW-BLE.bin)) {
        if ($env:GITHUB_ACTIONS -eq 'true' -and (Get-Content dist/LinkW/VERSION -Raw).Trim() -cne $version) {
            throw 'LinkE and LinkW must use the same release version'
        }
        & ./dist/linkectl.exe ble verify
        if ($LASTEXITCODE) {throw 'LinkW firmware verification failed'}
    }
    foreach($name in 'linke.cfg','swd.cfg','wch-sdi.cfg','arm-id.cfg','wch-id.cfg') {
        if((Get-FileHash "Openocd/$name").Hash -ne (Get-FileHash "dist/$name").Hash) {
            throw "Stale configuration: $name. Run WCHLink-Mul/build.ps1"
        }
    }
    $names=git -c core.quotePath=false ls-files
    if($LASTEXITCODE){throw 'No Git index'}
    if ((Get-FileHash PCSoftware/data/chip-id.csv).Hash -ne (Get-FileHash dist/chip-id.csv).Hash) {
        throw 'Stale chip table. Run PCSoftware/build-host.ps1'
    }
    foreach($p in $names) {
        if($p -cin @('WCH-LinkUserManual.pdf','WCH-LinkSCH.pdf')){continue}
        if($p -cnotmatch '^(Openocd|WCHLink-Mul|PCSoftware)/|^(README\.md|\.gitattributes|\.gitignore|\.github/workflows/build\.yml)$'){throw "Unexpected project path: $p"}
        if($p -match '(^|/)build/|\.(bin|dll|exe|zip|log|hex|ihex|elf|axf|dump|s19|map|srec|dfu)$'){throw "Unexpected file: $p"}
    }
    Write-Host "Source files checked: $($names.Count)"
} finally {Pop-Location}
