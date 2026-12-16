<#
.SYNOPSIS
    Xoá nhanh toàn bộ dữ liệu chỉ tiêu (target_assignment, target_plan_draft, target_plan_version,
    employee_target_ack, target_assignment_feedback) cho các năm 2027 và 2028 (mặc định) để test lại từ đầu.

.EXAMPLE
    .\Source\Fall26_SEP490_G54\scripts\reset-targets-2027-2028.ps1
    .\Source\Fall26_SEP490_G54\scripts\reset-targets-2027-2028.ps1 -Years 2027,2028,2029
#>
param(
    [int[]]$Years = @(2027, 2028),
    [string]$DbHost = "localhost",
    [int]$DbPort = 5432
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$envFile = Join-Path $repoRoot "docker\.env"
if (-not (Test-Path $envFile)) {
    throw "Không tìm thấy file cấu hình: $envFile"
}

$settings = @{}
Get-Content $envFile | ForEach-Object {
    if ($_ -match '^\s*([A-Za-z0-9_]+)\s*=(.*)$') {
        $settings[$Matches[1]] = $Matches[2].Trim()
    }
}

$pgDb = if ($settings.ContainsKey("POSTGRES_DB")) { $settings["POSTGRES_DB"] } else { "bpms_db" }
$pgUser = if ($settings.ContainsKey("POSTGRES_USER")) { $settings["POSTGRES_USER"] } else { "postgres" }
$pgPwd = if ($settings.ContainsKey("POSTGRES_PASSWORD")) { $settings["POSTGRES_PASSWORD"] } else { "postgres" }

$yearList = ($Years | ForEach-Object { [int]$_ }) -join ", "
$likeClause = ($Years | ForEach-Object { "code LIKE '$([int]$_)%'" }) -join " OR "
$likeClauseP = ($Years | ForEach-Object { "p.code LIKE '$([int]$_)%'" }) -join " OR "

$sql = @"
BEGIN;
DELETE FROM target_assignment_feedback WHERE target_assignment_id IN (
    SELECT t.id FROM target_assignment t
    JOIN evaluation_period p ON p.id = t.evaluation_period_id
    WHERE $likeClauseP
);
DELETE FROM target_plan_version WHERE year IN ($yearList);
DELETE FROM target_plan_draft WHERE year IN ($yearList);
DELETE FROM employee_target_ack WHERE year IN ($yearList);
DELETE FROM target_assignment WHERE evaluation_period_id IN (
    SELECT id FROM evaluation_period WHERE $likeClause
);
COMMIT;

SELECT p.code AS year, t.status, count(*) AS kpi_count
FROM target_assignment t
JOIN evaluation_period p ON p.id = t.evaluation_period_id
WHERE t.parent_assignment_id IS NULL AND p.period_type = 'YEAR'
GROUP BY 1, 2
ORDER BY 1;
"@

Write-Host "Đang xoá dữ liệu chỉ tiêu các năm: $yearList (DB: $pgDb @ ${DbHost}:${DbPort})..." -ForegroundColor Cyan

$localPsql = Get-Command psql -ErrorAction SilentlyContinue
if ($localPsql) {
    $env:PGPASSWORD = $pgPwd
    $env:PGCLIENTENCODING = "UTF8"
    & $localPsql.Source -h $DbHost -p $DbPort -U $pgUser -d $pgDb -v ON_ERROR_STOP=1 -c $sql
    $exitCode = $LASTEXITCODE
    Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
} else {
    $dockerHost = if ($DbHost -eq "localhost" -or $DbHost -eq "127.0.0.1") { "host.docker.internal" } else { $DbHost }
    docker exec -e PGPASSWORD=$pgPwd -e PGCLIENTENCODING=UTF8 docker-postgres-1 `
        psql -h $dockerHost -p $DbPort -U $pgUser -d $pgDb -v ON_ERROR_STOP=1 -c $sql
    $exitCode = $LASTEXITCODE
}

if ($exitCode -ne 0) {
    throw "Xoá dữ liệu thất bại (exit code: $exitCode)."
}

Write-Host "Hoàn tất xoá dữ liệu chỉ tiêu năm: $yearList." -ForegroundColor Green
