$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force dist | Out-Null
    $cs="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    & $cs /nologo /codepage:65001 /target:library /platform:x86 /optimize+ /out:dist/LinkE.dll LinkApi.cs Firmware.cs LinkIap.cs ChipDetector.cs
    if ($LASTEXITCODE) {throw 'LinkE API build failed'}
    foreach ($target in 'winexe','exe') {
        $name=if ($target -eq 'winexe') {'LinkE-Switcher'} else {'linkectl'}
        & $cs /nologo /codepage:65001 /platform:x86 /optimize+ "/target:$target" "/out:dist/$name.exe" /reference:dist/LinkE.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll Program.cs
        if ($LASTEXITCODE) {throw "Build failed: $name"}
    }
    & ./dist/linkectl.exe list
} finally {Pop-Location}
