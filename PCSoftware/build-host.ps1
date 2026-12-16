$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    New-Item -ItemType Directory -Force dist | Out-Null
    Copy-Item PCSoftware/data/chip-id.csv dist/
    Copy-Item Openocd/linke.cfg,Openocd/swd.cfg,Openocd/wch-sdi.cfg,Openocd/arm-id.cfg,Openocd/wch-id.cfg dist/
    $cs="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    & $cs /nologo /codepage:65001 /target:library /platform:x86 /optimize+ /out:dist/LinkE.dll PCSoftware\src\LinkApi.cs PCSoftware\src\Firmware.cs PCSoftware\src\LinkIap.cs PCSoftware\src\ChipDetector.cs
    if ($LASTEXITCODE) {throw 'LinkE API build failed'}
    foreach ($target in 'winexe','exe') {
        $name=if ($target -eq 'winexe') {'LinkE-Switcher'} else {'linkectl'}
        & $cs /nologo /codepage:65001 /platform:x86 /optimize+ "/target:$target" "/out:dist/$name.exe" /reference:dist/LinkE.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll PCSoftware\src\Program.cs
        if ($LASTEXITCODE) {throw "Build failed: $name"}
    }
    & ./dist/linkectl.exe list
} finally {Pop-Location}
