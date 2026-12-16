[CmdletBinding()]
param(
    [string]$Destination = "$PSScriptRoot/../dist/OpenOCD",
    [string]$Gcc = "C:/msys64/mingw64/bin/gcc.exe",
    [int]$Jobs = 6
)
$ErrorActionPreference = 'Stop'
$build = "$PSScriptRoot/build/win64"
$compiler = (Resolve-Path -LiteralPath $Gcc).Path
$env:PATH = "$(Split-Path -Parent $compiler);$env:PATH"
$dest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
& cmake -S $PSScriptRoot -B $build -G Ninja -DCMAKE_BUILD_TYPE=Release "-DCMAKE_C_COMPILER=$compiler" '-DCMAKE_C_FLAGS_RELEASE=-O2 -DNDEBUG'
if ($LASTEXITCODE) { throw 'CMake configuration failed' }
& cmake --build $build --parallel $Jobs
if ($LASTEXITCODE) { throw 'OpenOCD compilation failed' }
& cmake --install $build --strip --prefix $dest
if ($LASTEXITCODE) { throw 'OpenOCD installation failed' }
& "$PSScriptRoot/test-windows.ps1" -Directory $dest
