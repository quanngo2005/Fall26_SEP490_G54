<#
.SYNOPSIS
  Read a dotenv file for testing. Masks secret-looking keys unless -Key is given.
.EXAMPLE
  read-env.ps1                          # list keys, secrets masked
  read-env.ps1 -Key SEED_DEMO_PASSWORD  # print one raw value
#>
param(
  [string]$Path = 'docker/.env',
  [string]$Key
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$full = [IO.Path]::GetFullPath((Join-Path $repo $Path))
if (-not $full.StartsWith($repo, [StringComparison]::OrdinalIgnoreCase)) {
  throw "Path must be inside the repo: $repo"
}
if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { throw "Not found: $Path" }

$vars = [ordered]@{}
foreach ($line in Get-Content -LiteralPath $full) {
  if ($line -match '^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_.]*)\s*=\s*(.*?)\s*$') {
    $value = $Matches[2]
    if ($value -match '^(["''])(.*)\1$') { $value = $Matches[2] }
    $vars[$Matches[1]] = $value
  }
}

if ($Key) {
  if (-not $vars.Contains($Key)) { throw "Key not set: $Key" }
  $vars[$Key]
  return
}

foreach ($name in $vars.Keys) {
  $v = $vars[$name]
  if ($name -match 'PASSWORD|KEY|SECRET|TOKEN' -and $v) { $v = '****' }
  elseif (-not $v) { $v = '(empty)' }
  "$name=$v"
}
