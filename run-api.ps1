param(
    # Demo day (yyyy-MM-dd) for this run only; overrides SEED_BUSINESS_DATE in docker/.env.
    [ValidateScript({
        $parsed = [datetime]::MinValue
        if (-not [datetime]::TryParseExact($_, "yyyy-MM-dd", [cultureinfo]::InvariantCulture, "None", [ref]$parsed)) {
            throw "Date must be a real day in the yyyy-MM-dd format, for example 2027-01-25."
        }
        $true
    })]
    [string]$Date
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$envFile = Join-Path $root "docker/.env"
if (-not (Test-Path $envFile)) {
    Copy-Item (Join-Path $root "docker/.env.example") $envFile
}

$settings = @{}
Get-Content $envFile | ForEach-Object {
    if ($_ -match '^\s*([A-Za-z0-9_]+)\s*=(.*)$') {
        $settings[$Matches[1]] = $Matches[2].Trim()
    }
}

$connectionString = [System.Data.Common.DbConnectionStringBuilder]::new()
$connectionString["Host"] = "localhost"
$connectionString["Port"] = 5432
$connectionString["Database"] = if ($settings.ContainsKey("POSTGRES_DB")) { $settings["POSTGRES_DB"] } else { "bpms_db" }
$connectionString["Username"] = if ($settings.ContainsKey("POSTGRES_USER")) { $settings["POSTGRES_USER"] } else { "postgres" }
$connectionString["Password"] = if ($settings.ContainsKey("POSTGRES_PASSWORD")) { $settings["POSTGRES_PASSWORD"] } else { "postgres" }

$env:ConnectionStrings__Postgres = $connectionString.ConnectionString
$env:Jwt__Key = if ($settings.ContainsKey("JWT_KEY")) { $settings["JWT_KEY"] } else { "" }
$env:ASPNETCORE_ENVIRONMENT = "Development"
# The same demo day the DbMigrator seeded with (SeedData__BusinessDate); Fixed is refused in Production.
$businessDate = if ($Date) { $Date } elseif ($settings["SEED_BUSINESS_DATE"]) { $settings["SEED_BUSINESS_DATE"] } else { "2027-01-18" }
$env:SeedData__BusinessDate = $businessDate
$env:BusinessClock__Mode = "Fixed"
$env:BusinessClock__BusinessDate = $businessDate
Write-Host "Business date: $businessDate"

$env:ASPNETCORE_URLS = "http://localhost:5000"
dotnet watch --project "$root/backend/src/G54.Api/G54.Api.csproj" run
if ($LASTEXITCODE -ne 0) {
    throw "The native API exited with code $LASTEXITCODE."
}
