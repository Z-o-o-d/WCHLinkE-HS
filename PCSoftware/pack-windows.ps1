# Build a portable bundle from an explicit list. Never archive the entire dist directory.
$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $stage=Join-Path $PSScriptRoot ("build/package-"+[guid]::NewGuid().ToString("N"))
    $app=Join-Path $stage 'LinkE-HS'
    New-Item -ItemType Directory -Force "$app/OpenOCD","$app/licenses",dist/packages | Out-Null
    foreach ($file in 'LinkE-HS.bin','LinkE-GUI.exe','LinkE-Monitor.exe','LinkE.dll','linkectl.exe','chip-id.csv',
                      'linke.cfg','swd.cfg','wch-sdi.cfg','arm-id.cfg','wch-id.cfg') {
        Copy-Item -LiteralPath "dist/$file" -Destination $app
    }
    $withLinkW=$env:GITHUB_ACTIONS -eq 'true' -or (Test-Path dist/LinkW/LinkW-BLE.bin)
    if ($withLinkW) {
        & ./dist/linkectl.exe ble verify
        if ($LASTEXITCODE) {throw 'Refusing to package an invalid LinkW image'}
        New-Item -ItemType Directory -Path "$app/LinkW" | Out-Null
        Copy-Item -LiteralPath dist/LinkW/LinkW-BLE.bin,dist/LinkW/VERSION,dist/LinkW/SHA256SUMS -Destination "$app/LinkW/"
    }
    Copy-Item PCSoftware/package-wch.ps1,Openocd/flash-hpm5e31.ps1,Openocd/hpm5e31_ec_io.cfg "$app/"
    New-Item -ItemType Directory -Path "$app/images" | Out-Null
    Copy-Item PCSoftware/docs/linke-board.png,PCSoftware/docs/linke-schematic.png,PCSoftware/docs/linke-gui.png "$app/images/"
    New-Item -ItemType Directory -Force "$app/hpm/soc" | Out-Null
    Copy-Item Openocd/hpm/LICENSE "$app/hpm/"
    foreach ($cfg in 'hpm5e00.cfg','hpm_common.cfg','hpm_common_csr.cfg','hpm_reset.cfg') {
        Copy-Item -LiteralPath "Openocd/hpm/soc/$cfg" -Destination "$app/hpm/soc/"
    }
    # The portable ZIP does not contain the source directories linked by README.
    $ref=if ($env:GITHUB_SHA -match '^[a-f0-9]{40}$') {$env:GITHUB_SHA} else {'main'}
    $repo="https://github.com/Z-o-o-d/WCHLinkE-HS"
    $readme=Get-Content README.md -Raw -Encoding utf8
    $readme=$readme.Replace('](PCSoftware/docs/','](images/')
    $readme=$readme -replace '\]\(((?:WCHLink-Mul|Openocd|PCSoftware)/)\)', ("]($repo/tree/$ref/"+'$1)')
    $readme=$readme -replace '\]\(((?:WCHLink-Mul|Openocd|PCSoftware|\.github)/[^)]+)\)', ("]($repo/blob/$ref/"+'$1)')
    Set-Content "$app/README.md" $readme -Encoding utf8
    Copy-Item WCHLink-Mul/src/cmsis/LICENSE "$app/licenses/CMSIS-DAP.txt"
    Copy-Item dist/OpenOCD/openocd.exe,dist/OpenOCD/*.dll "$app/OpenOCD/"
    foreach ($name in 'scripts','COPYING','LICENSES') {
        $path="dist/OpenOCD/$name"
        if (Test-Path -LiteralPath $path) {Copy-Item -LiteralPath $path -Destination "$app/OpenOCD/" -Recurse}
    }
    $fw=[Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$app/LinkE-HS.bin"))
    if ($fw -cnotmatch 'LinkE-HS (v2\.1\.(?:0|[1-9][0-9]*)|local\d{14}) \| Docs: '){throw 'Unversioned binary'}
    $label=$Matches[1]
    $version=$label -creplace '^v',''
    Set-Content "$app/VERSION" $version -Encoding ascii
    foreach ($file in Get-ChildItem -LiteralPath $app -File -Recurse) {
        if ($file.Extension -match '^\.(hex|ihex|bin|elf|log|axf|s19|srec|dump|map|dfu)$' -and
            $file.FullName -notin @("$app\LinkE-HS.bin","$app\LinkW\LinkW-BLE.bin")) {
            throw "Unexpected file in release: $($file.Name)"
        }
    }
    $zip=Join-Path (Resolve-Path dist/packages).Path 'LinkE-HS-Windows.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($stage,"$stage.zip")
    Copy-Item -LiteralPath "$stage.zip" -Destination $zip -Force
    Copy-Item dist/LinkE-HS.bin dist/packages/LinkE-HS.bin -Force
    $assets=@($zip,'dist/packages/LinkE-HS.bin')
    if ($withLinkW) {
        Copy-Item "$app/LinkW/LinkW-BLE.bin" dist/packages/LinkW-BLE.bin -Force
        $assets+='dist/packages/LinkW-BLE.bin'
    }
    Get-FileHash -LiteralPath $assets | ForEach-Object {
        "$($_.Hash)  $(Split-Path $_.Path -Leaf)"
    } | Set-Content dist/packages/SHA256SUMS -Encoding ascii
    Write-Host "Packaged LinkE-HS $label"
} finally { Pop-Location }
