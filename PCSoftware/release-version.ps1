# Compute the stable version from release tags, never from the global workflow run number.
param([string[]]$Tags,[string[]]$AtHead)
$ErrorActionPreference='Stop'
if (!$PSBoundParameters.ContainsKey('Tags')) {
    $Tags=@(git tag --list 'v2.1.*')
    if($LASTEXITCODE){throw 'Cannot list release tags'}
    $AtHead=@(git tag --points-at HEAD --list 'v2.1.*')
    if($LASTEXITCODE){throw 'Cannot list tags for this commit'}
}
$pattern='^v2\.1\.(0|[1-9][0-9]*)$'
$existing=@($AtHead | Where-Object {$_ -cmatch $pattern} | Sort-Object { [long]$_.Substring(5) } -Descending)
if($existing.Count){return $existing[0].Substring(1)}
$patch=0L
foreach($tag in $Tags){
    if($tag -cmatch $pattern){$patch=[Math]::Max($patch,([long]$Matches[1])+1L)}
}
"2.1.$patch"
