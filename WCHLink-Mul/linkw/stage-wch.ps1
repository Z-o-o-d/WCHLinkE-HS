# Prepare an isolated WCH-LinkUtility directory. No device access, no launch.
param([string]$Utility="$PSScriptRoot/../../dist/WCH/WCH-LinkUtility")
$ErrorActionPreference='Stop'
$dist=(Resolve-Path "$PSScriptRoot/../../dist").Path
$version=(Get-Content -LiteralPath "$dist/LinkW/VERSION" -Raw).Trim()
if($version -cnotmatch '^(local[0-9]{14}|2\.1\.(0|[1-9][0-9]*))$'){throw 'Invalid LinkW version'}
$label=if($version.StartsWith('local')){$version}else{"v$version"}
$bin="$dist/LinkW/LinkW-BLE.bin"
$hash=(Get-FileHash -LiteralPath $bin).Hash
if((Get-Content "$dist/LinkW/SHA256SUMS" -Raw).Trim() -cne "$hash  LinkW-BLE.bin"){throw 'SHA256 mismatch'}
$app=[IO.File]::ReadAllBytes($bin)
$online='Firmware_Link/FIRMWARE_CH32V208.bin'
$full='Firmware_Link/WCH-LinkW-APP-IAP.bin'
$stock=[IO.File]::ReadAllBytes((Resolve-Path "$Utility/$online"))
$recovery=[IO.File]::ReadAllBytes((Resolve-Path "$Utility/$full"))
if($recovery.Length -ne $stock.Length+8192 -or
   ![Linq.Enumerable]::SequenceEqual([byte[]]$recovery[8192..($recovery.Length-1)],$stock)){
    throw 'Unknown factory image layout'
}
if($app.Length -lt 1028 -or $app.Length -gt $stock.Length -or $app.Length -gt 112KB -or
   ![Text.Encoding]::ASCII.GetString($app,0,256).Contains("LinkW-BLE $label`0") -or
   $app[0] -ne 0x6f -or [BitConverter]::ToUInt32($app,56) -ne 0x2000 -or
   [BitConverter]::ToUInt32($app,80) -ne 0x12345678 -or
   [BitConverter]::ToUInt32($app,84) -ne 0x39373533 -or
   [BitConverter]::ToUInt32($app,1024) -ne 0x2000){
    throw 'Invalid LinkW application'
}
$dir=Join-Path $dist "LinkW-WCH-$version"
if(Test-Path -LiteralPath $dir){throw "Already staged: $dir"}
New-Item -ItemType Directory -Path $dir | Out-Null
foreach($item in 'WCH-LinkUtility.exe','McuCompilerDll.dll','libusb-1.0.dll','version.txt','Drv_Link','Firmware_Link','Doc'){
    Copy-Item -LiteralPath "$Utility/$item" -Destination $dir -Recurse
}
# Keep the stock metadata and offline image intact. Do not carry over any
# previously selected target image, auto-download or protection settings.
Copy-Item -LiteralPath $bin -Destination "$dir/$online" -Force
if((Get-FileHash "$dir/$online").Hash -ne $hash -or
   (Get-FileHash "$dir/$full").Hash -ne (Get-FileHash "$Utility/$full").Hash -or
   (Get-FileHash "$dir/WCH-LinkUtility.exe").Hash -ne (Get-FileHash "$Utility/WCH-LinkUtility.exe").Hash){
    throw 'Staging verification failed'
}
@"
Experimental LinkW-BLE $label
$hash  $online
Only the LinkW online application file is customized. The utility and its
version prompt are from WCH. The prompt may show the stock firmware version.
Do not flash this file at address zero or use the target MCU download box.
Do not change read protection. Offline APP-IAP is still the factory file.
The custom app has no software IAP re-entry yet. Hardware recovery while
retaining protection has not been verified.
"@ | Set-Content -LiteralPath "$dir/READ-ME-FIRST.txt" -Encoding ascii
Write-Host "Staged, not launched: $dir"
