param(
    [string]$Destination = (Join-Path (Split-Path -Parent $PSScriptRoot) 'dist'),
    [string]$Rv = 'C:\MounRiver\MounRiver_Studio3\resources\app\resources\win32\components\WCH\OpenOCD\OpenOCD\bin',
    [string]$Jtag = 'C:\WCH\WCHLinkEJtagUpdTool',
    [string]$Isp = 'C:\MounRiver\MounRiver_Studio3\resources\app\resources\win32\components\WCH\Others\WCHISPTool\default',
    [switch]$IspOnly,
    [string]$Utility = 'C:\MounRiver\MounRiver_Studio3\resources\app\resources\win32\components\WCH\Others\SWDTool\default'
)
$ErrorActionPreference='Stop'
$entries=@(@($Jtag,'WCHLinkEJtagUpdTool'),@($Utility,'WCH-LinkUtility'))
if($IspOnly){$entries=@()}
if(Test-Path -LiteralPath "$Isp/WCHISPTool_CH32Vxxx/WCHISPTool_CH32Vxxx.exe"){
    $entries+=,@($Isp,'WCHISPTool')
}elseif($IspOnly -or $PSBoundParameters.ContainsKey('Isp')){throw "WCHISPStudio not found: $Isp"}
foreach($pair in $entries) {
    $dir=Join-Path $Destination "WCH\$($pair[1])"
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Get-ChildItem -LiteralPath $pair[0] | Copy-Item -Destination $dir -Force -Recurse
    foreach($file in (Get-ChildItem -LiteralPath $pair[0] -Recurse -File)) {
        $copy=Join-Path $dir $file.FullName.Substring($pair[0].Length+1)
        if ((Get-FileHash -LiteralPath $copy).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {throw "Copy mismatch: $copy"}
    }
}
if(!$IspOnly -and (Test-Path -LiteralPath "$Rv/wch-dual-core.cfg")) {
    New-Item -ItemType Directory -Force "$Destination/OpenOCD-RV" | Out-Null
    Copy-Item "$Rv/*.dll","$Rv/openocd.exe","$Rv/wch-dual-core.cfg" "$Destination/OpenOCD-RV" -Force
}
