<#
.SYNOPSIS
  Local-only: log a seeded demo account in against the native API and print a
  browser snippet that stores the session under `g54.auth.session`.

.DESCRIPTION
  Reads docker/.env in memory (SEED_DEMO_PASSWORD), calls POST /auth/login and
  writes ONE line of JavaScript to stdout. The password is never printed. The
  snippet contains a short-lived local access/refresh token: run it in the
  browser pane only, never paste it into chat, docs, commits or tests.

.EXAMPLE
  ./scripts/dev-login.ps1 -Email so1@bpms.com
#>
param(
    [Parameter(Mandatory = $true)][string]$Email,
    [string]$ApiBase = "http://localhost:5000"
)

$ErrorActionPreference = "Stop"

if ($ApiBase -notmatch '^https?://(localhost|127\.0\.0\.1|\[::1\]|[a-z0-9.-]+\.localhost)(:\d+)?$') {
    throw "dev-login only targets local development hosts."
}

$envFile = Join-Path $PSScriptRoot "..\docker\.env"
$password = $null
Get-Content -LiteralPath $envFile | ForEach-Object {
    if ($_ -match '^\s*SEED_DEMO_PASSWORD\s*=(.*)$') { $password = $Matches[1].Trim() }
}
if (-not $password) { throw "SEED_DEMO_PASSWORD is missing from docker/.env." }

$body = @{ email = $Email; password = $password } | ConvertTo-Json
$auth = Invoke-RestMethod -Method Post -Uri "$ApiBase/auth/login" -ContentType "application/json" -Body $body
$password = $null

# Escape non-ASCII so Vietnamese names survive any console encoding.
$session = $auth | ConvertTo-Json -Depth 5 -Compress -EscapeHandling EscapeNonAscii
$quoted = $session | ConvertTo-Json -Compress -EscapeHandling EscapeNonAscii
"localStorage.removeItem('g54.auth.session');sessionStorage.setItem('g54.auth.session',$quoted);location.assign('/home');"
