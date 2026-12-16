[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidatePattern('^[A-Fa-f0-9]{10}$')][string]$Id,
    [string]$Image,
    [string]$OpenOcd,
    [string]$Scripts = "$PSScriptRoot/hpm",
    [switch]$Write
)
$ErrorActionPreference='Stop'
$Id=$Id.ToUpperInvariant()
if (!$OpenOcd) {
    $OpenOcd="$PSScriptRoot/OpenOCD/openocd.exe"
    if (!(Test-Path -LiteralPath $OpenOcd)) { $OpenOcd="$PSScriptRoot/../dist/OpenOCD/openocd.exe" }
}
$exe=(Resolve-Path -LiteralPath $OpenOcd).Path
$cfg=(Resolve-Path -LiteralPath $Scripts).Path
if($Write) {
    if(!$Image){throw 'Specify the DO application with -Image outside this repository'}
    $path=(Resolve-Path -LiteralPath $Image).Path
    if($path -match '[{}\r\n]' -or [IO.Path]::GetExtension($path) -ne '.bin') {throw 'Expected a binary application file'}
    $n=(Get-Item -LiteralPath $path).Length
    if($n -lt 1 -or $n -gt 159744){throw 'Outside the tested DO application region (159744 bytes)'}
    $file=$path.Replace('\','/')
    Write-Host "DO application A @ 0x80040000, $n bytes, SHA256 $((Get-FileHash -LiteralPath $path).Hash)"
}
Push-Location $PSScriptRoot
try {
    $opts=@('-s',$cfg,'-f','linke.cfg','-c',"adapter serial $Id",'-f','soc/hpm5e00.cfg','-f','hpm5e31_ec_io.cfg','-c','gdb port disabled; tcl port disabled; telnet port disabled','-c','init')
    $tag="HPM_SCAN_OK_$Id"
    if($Write){
        $tag="DO_VERIFY_OK_$Id"
        $opts+=@('-c','reset init','-c',"echo [flash write_image erase {$file} 0x80040000 bin]",'-c',"echo [verify_image {$file} 0x80040000 bin]",'-c',"echo $tag",'-c','reset run')
    } else {
        $opts+=@('-c','scan_chain','-c',"echo $tag")
    }
    $result=& $exe @opts -c shutdown 2>&1 | ForEach-Object {"$_"; Write-Host "$_"}
    if($LASTEXITCODE -or !($result -match $tag) -or !($result -match 'tap/device found: 0x1000563d') -or !($result -match "serial=$Id") -or ($result -match '^Error:')){throw 'HPM operation failed; check the probe, target and USB connection'}
} finally {Pop-Location}
