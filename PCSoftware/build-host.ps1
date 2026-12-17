$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    New-Item -ItemType Directory -Force dist | Out-Null
    Copy-Item PCSoftware/data/chip-id.csv dist/
    Copy-Item Openocd/linke.cfg,Openocd/swd.cfg,Openocd/wch-sdi.cfg,Openocd/arm-id.cfg,Openocd/wch-id.cfg dist/
    $cs="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    & $cs /nologo /codepage:65001 /target:library /platform:x86 /optimize+ /out:dist/LinkE.dll PCSoftware\src\LinkApi.cs PCSoftware\src\ProbeLog.cs PCSoftware\src\Firmware.cs PCSoftware\src\LinkIap.cs PCSoftware\src\ChipDetector.cs
    if ($LASTEXITCODE) {throw 'LinkE API build failed'}
    dotnet build PCSoftware/Wireless/linkectl.csproj -c Release -o PCSoftware/build/cli -p:DebugType=None
    if ($LASTEXITCODE) {throw 'CLI build failed'}

    Copy-Item PCSoftware/build/cli/linkectl.exe dist/ -Force
    & $cs /nologo /codepage:65001 /target:winexe /platform:x86 /optimize+ /reference:System.Web.Extensions.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /out:dist/LinkE-Monitor.exe PCSoftware\Monitor\Program.cs
    if ($LASTEXITCODE) {throw 'Monitor build failed'}
    $project='PCSoftware/Gui/LinkE-GUI.csproj'
    # The .NET Framework targeting pack supplies WPF. No third-party GUI packages.
    $output=Join-Path $PSScriptRoot 'build/gui'
    $version=(Get-Content WCHLink-Mul/VERSION -Raw).Trim()
    $versionArgs=@("-p:InformationalVersion=$version","-p:IncludeSourceRevisionInInformationalVersion=false")
    if ($version -match '^2\.1\.\d+$') {$versionArgs+="-p:Version=$version"}
    dotnet build $project @versionArgs -c Release -o $output -p:DebugType=None -p:DebugSymbols=false
    if ($LASTEXITCODE -or !(Test-Path "$output/LinkE-GUI.exe")) {throw 'WPF build failed'}
    Copy-Item -LiteralPath "$output/LinkE-GUI.exe" -Destination dist -Force
    & ./dist/linkectl.exe list
} finally {Pop-Location}
