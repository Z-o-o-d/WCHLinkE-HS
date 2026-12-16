param([Parameter(Mandatory=$true)][string]$Directory)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path -LiteralPath $Directory).Path
$old=$env:PATH
try {
    # Never satisfy a missing runtime dependency from the development environment.
    $env:PATH="$env:SystemRoot\System32;$env:SystemRoot"
    $files='openocd.exe','libusb-1.0.dll','libhidapi-0.dll','libftdi1.dll','libjaylink-0.dll'
    foreach($name in $files) {
        if(!(Test-Path -LiteralPath "$dir/$name" -PathType Leaf)){throw "Missing: $name"}
    }
    $argsList=@('-f',"$PSScriptRoot/linke.cfg",
        '-c','jtag newtap hpm cpu -irlen 5',
        '-c','target create hpm.cpu testee -chain-position hpm.cpu',
        '-c','flash bank xpi0 hpm_xpi 0x80000000 0x100000 1 1 hpm.cpu 0xF3000000 0x5 0x1000',
        '-c','echo [adapter list]; shutdown')
    $lines=& "$dir/openocd.exe" @argsList 2>&1
    $code=$LASTEXITCODE
    $log=($lines | ForEach-Object {"$_"}) -join "`n"
    if($code -ne 0 -or $log -match '(?im)^Error:'){throw "OpenOCD failed ($code) $log"}
    $actual=@([regex]::Matches($log,'(?m)^([\w-]+)\s+\{([^}]+)\}') | ForEach-Object {
        $_.Groups[1].Value+' '+$_.Groups[2].Value.Trim()
    })
    $expected=Get-Content -LiteralPath "$PSScriptRoot/windows/adapters.txt"
    $diff=Compare-Object $expected $actual
    if($diff){throw "Adapter or transport mismatch: $($diff | Out-String)"}
    Write-Host "Passed: CMSIS-DAP bulk, hpm_xpi and $($actual.Count) adapter transport profiles"
    $files | ForEach-Object {
        $name=$_
        "$((Get-FileHash -LiteralPath "$dir/$name").Hash)  $name"
    } | Set-Content -LiteralPath "$dir/SHA256SUMS" -Encoding ascii
} finally { $env:PATH=$old }
