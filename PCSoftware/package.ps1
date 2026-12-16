$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    & "$PSScriptRoot/check.ps1"
    $state=git status --porcelain --untracked-files=no
    if ($LASTEXITCODE -or $state) {throw 'Commit tracked changes before packaging HEAD.'}
    New-Item -ItemType Directory -Force dist/packages | Out-Null
    git archive --format=zip --prefix=LinkE-HS/ -o dist/packages/LinkE-HS.zip HEAD
    if ($LASTEXITCODE) {throw 'Could not package source'}
    & "$PSScriptRoot/pack-windows.ps1"
    Get-Item dist/packages/LinkE-HS.zip,dist/packages/LinkE-HS-Windows.zip | Select-Object Name,Length
} finally { Pop-Location }
