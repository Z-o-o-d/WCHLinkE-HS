$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force build | Out-Null
    $cs="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    & $cs /nologo /platform:x86 /out:build/DetectorTests.exe /reference:dist/LinkE.dll DetectorTests.cs
    if($LASTEXITCODE){throw 'Detector tests failed to compile'}
    Copy-Item dist/LinkE.dll,dist/chip-id.csv build
    & ./build/DetectorTests.exe
    if($LASTEXITCODE){throw 'Detector test failed'}
    $names=git -c core.quotePath=false ls-files
    if($LASTEXITCODE){throw 'No Git index'}
    $wch=@{}
    foreach($p in $names) {
        if($p -match '^(build/|dist/stage/)|\.(log|hex|ihex|elf|axf|dump|s19|map|srec|dfu)$'){throw "Unexpected file: $p"}
        if($p -match '\.bin$' -and $p -ne 'dist/LinkE-HS.bin' -and $p -notmatch '^dist/WCH/') {throw "Unexpected image: $p"}
        if($p -like 'dist/WCH/*'){ $wch[$p]=(Get-FileHash -LiteralPath $p).Hash }
    }
    if($wch.Count -ne 41){throw 'Unexpected WCH tool set'}
    Write-Host "Git paths checked: $($names.Count), WCH files: $($wch.Count)"
} finally {Pop-Location}
