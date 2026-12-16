$ErrorActionPreference='Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    & "$PSScriptRoot/check.ps1"
    $state=git status --porcelain --untracked-files=no
    if ($LASTEXITCODE -or $state) {throw 'Commit tracked changes before packaging HEAD.'}
    New-Item -ItemType Directory -Force dist/packages | Out-Null
    foreach ($name in 'LinkE-HS','LinkE-HS-Windows') {
        $tree=if ($name -eq 'LinkE-HS') {'HEAD'} else {'HEAD:dist'}
        $zip="dist/packages/$name.zip"
        git archive --format=zip --prefix=LinkE-HS/ -o $zip $tree
        if ($LASTEXITCODE) {throw "Could not package $tree"}
        Get-Item -LiteralPath $zip | Select-Object Name,Length
    }
} finally { Pop-Location }
