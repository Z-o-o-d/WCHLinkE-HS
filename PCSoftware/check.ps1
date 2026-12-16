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
    foreach($name in 'linke.cfg','swd.cfg','wch-sdi.cfg','arm-id.cfg','wch-id.cfg') {
        if((Get-FileHash "Openocd/$name").Hash -ne (Get-FileHash "dist/$name").Hash) {
            throw "Stale configuration: $name. Run WCHLink-Mul/build.ps1"
        }
    }
    $names=git -c core.quotePath=false ls-files
    if($LASTEXITCODE){throw 'No Git index'}
    $wch=@{}
    foreach($p in $names) {
        if($p -cnotmatch '^(Openocd|WCHLink-Mul|PCSoftware|dist)/|^(README\.md|\.gitattributes|\.gitignore)$'){throw "Unexpected project path: $p"}
    }
    foreach($p in $names) {
        if($p -match '(^|/)build/|^dist/(stage|packages)/|\.(log|hex|ihex|elf|axf|dump|s19|map|srec|dfu)$'){throw "Unexpected file: $p"}
        if($p -match '\.bin$' -and $p -ne 'dist/LinkE-HS.bin' -and $p -notmatch '^dist/WCH/') {throw "Unexpected image: $p"}
        if($p -like 'dist/WCH/*'){ $wch[$p]=(Get-FileHash -LiteralPath $p).Hash }
    }
    if($wch.Count -ne 41){throw 'Unexpected WCH tool set'}
    Write-Host "Git paths checked: $($names.Count), WCH files: $($wch.Count)"
} finally {Pop-Location}
