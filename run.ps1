param(
    [switch]$Docker,
    [switch]$Stop,
    # DEV ONLY: wipe the sample business data (targets, work, submissions, ...) before migrating, so the seed
    # rebuilds it. Use it when the migration fails after the seed changed (see reset_dev_business_data.sql).
    [switch]$ResetDevData,
    [ValidateRange(1, 3600)]
    [int]$FrontendTimeoutSeconds = 600,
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
$apiUrl = "http://localhost:5000/health"
$frontendUrl = "http://localhost:4200/login"
$composeFile = Join-Path $root "docker/docker-compose.yml"
$envFile = Join-Path $root "docker/.env"

function Import-DevelopmentEnvironment {
    if (-not (Test-Path $envFile)) {
        Copy-Item (Join-Path $root "docker/.env.example") $envFile
    }

    $settings = @{}
    Get-Content $envFile | ForEach-Object {
        if ($_ -match '^\s*([A-Za-z0-9_]+)\s*=(.*)$') {
            $settings[$Matches[1]] = $Matches[2].Trim()
        }
    }

    $env:POSTGRES_DB = if ($settings.ContainsKey("POSTGRES_DB")) { $settings["POSTGRES_DB"] } else { "bpms_db" }
    $env:POSTGRES_USER = if ($settings.ContainsKey("POSTGRES_USER")) { $settings["POSTGRES_USER"] } else { "postgres" }
    $env:POSTGRES_PASSWORD = if ($settings.ContainsKey("POSTGRES_PASSWORD")) { $settings["POSTGRES_PASSWORD"] } else { "postgres" }
    $env:BootstrapAdmin__Enabled = if ($settings.ContainsKey("BOOTSTRAP_ADMIN_ENABLED")) { $settings["BOOTSTRAP_ADMIN_ENABLED"] } else { "false" }
    $env:BootstrapAdmin__Email = if ($settings.ContainsKey("BOOTSTRAP_ADMIN_EMAIL")) { $settings["BOOTSTRAP_ADMIN_EMAIL"] } else { "" }
    $env:BootstrapAdmin__Password = if ($settings.ContainsKey("BOOTSTRAP_ADMIN_PASSWORD")) { $settings["BOOTSTRAP_ADMIN_PASSWORD"] } else { "" }
    $env:SeedData__DemoPassword = if ($settings.ContainsKey("SEED_DEMO_PASSWORD")) { $settings["SEED_DEMO_PASSWORD"] } else { "" }
    # One demo day for the seed and the API's fixed business clock (Development only).
    $businessDate = if ($Date) { $Date } elseif ($settings["SEED_BUSINESS_DATE"]) { $settings["SEED_BUSINESS_DATE"] } else { "2027-01-18" }
    $env:SeedData__BusinessDate = $businessDate
    $env:BusinessClock__Mode = "Fixed"
    $env:BusinessClock__BusinessDate = $businessDate
    # Docker Compose reads this name; the process environment wins over docker/.env.
    $env:SEED_BUSINESS_DATE = $businessDate
    Write-Host "Business date: $businessDate"
    $env:Jwt__Key = if ($settings.ContainsKey("JWT_KEY")) { $settings["JWT_KEY"] } else { "" }

    $connectionString = [System.Data.Common.DbConnectionStringBuilder]::new()
    $connectionString["Host"] = "localhost"
    $connectionString["Port"] = 5432
    $connectionString["Database"] = $env:POSTGRES_DB
    $connectionString["Username"] = $env:POSTGRES_USER
    $connectionString["Password"] = $env:POSTGRES_PASSWORD
    $env:ConnectionStrings__Postgres = $connectionString.ConnectionString
}

# Runs backend/src/G54.DAL/Scripts/reset_dev_business_data.sql inside the postgres container. The file is copied in
# instead of piped so its UTF-8 text survives Windows PowerShell's native-command encoding.
function Reset-DevBusinessData {
    $script = Join-Path $root "backend/src/G54.DAL/Scripts/reset_dev_business_data.sql"
    if (-not (Test-Path $script)) {
        throw "Reset script not found: $script"
    }

    Write-Warning "-ResetDevData: wiping the sample business data of database '$($env:POSTGRES_DB)' (targets, work, submissions, evaluations, appeals, risk events). Organization, accounts, roles and the KPI catalog are kept."

    $ready = $false
    for ($attempt = 0; $attempt -lt 30 -and -not $ready; $attempt++) {
        docker compose --env-file $envFile -f $composeFile exec -T postgres pg_isready -U $env:POSTGRES_USER -d $env:POSTGRES_DB *> $null
        $ready = $LASTEXITCODE -eq 0
        if (-not $ready) { Start-Sleep -Seconds 2 }
    }
    if (-not $ready) {
        throw "PostgreSQL did not become ready; the dev data was not reset."
    }

    docker compose --env-file $envFile -f $composeFile cp $script postgres:/tmp/reset_dev_business_data.sql
    if ($LASTEXITCODE -ne 0) {
        throw "Could not copy the reset script into the postgres container."
    }
    docker compose --env-file $envFile -f $composeFile exec -T postgres psql -U $env:POSTGRES_USER -d $env:POSTGRES_DB -v ON_ERROR_STOP=1 -f /tmp/reset_dev_business_data.sql
    if ($LASTEXITCODE -ne 0) {
        throw "Resetting the dev data failed; nothing was reseeded."
    }
}

function Test-Endpoint {
    param([string]$Uri)

    try {
        $response = Invoke-WebRequest -Uri $Uri -UseBasicParsing -TimeoutSec 10
        return $response.StatusCode -ge 200 -and $response.StatusCode -lt 400
    } catch {
        return $false
    }
}

function Wait-ForEndpoint {
    param(
        [string]$Uri,
        [string]$ServiceName,
        [int]$TimeoutSeconds
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (Test-Endpoint -Uri $Uri) {
            return
        }

        Start-Sleep -Seconds 2
    }

    throw "$ServiceName did not become ready at $Uri within $TimeoutSeconds seconds. Check its PowerShell window for startup errors."
}

if ($Stop) {
    if (Get-Command docker -ErrorAction SilentlyContinue) {
        $composeEnvFile = if (Test-Path $envFile) { $envFile } else { Join-Path $root "docker/.env.example" }
        docker compose --env-file $composeEnvFile -f $composeFile down
    }
    Get-Job -Name "G54-*" -ErrorAction SilentlyContinue | Stop-Job | Remove-Job
    exit 0
}

if ($Docker) {
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
        throw "Docker is not installed or not available in PATH."
    }
    Import-DevelopmentEnvironment

    Write-Host "Starting G54 Docker stack:"
    Write-Host "  Frontend: http://localhost:8080/login"
    Write-Host "  API:      http://localhost:5000"
    Write-Host "  Swagger:  http://localhost:5000/swagger"
    Write-Host "  pgAdmin:  http://localhost:5050"

    docker compose --env-file $envFile -f $composeFile up --build
    exit $LASTEXITCODE
}

if (Get-Command docker -ErrorAction SilentlyContinue) {
    Import-DevelopmentEnvironment
    docker compose --env-file $envFile -f $composeFile stop api frontend
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to stop the Docker API and frontend services before starting native development."
    }

    docker compose --env-file $envFile -f $composeFile up -d postgres redis pgadmin
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to start PostgreSQL, Redis, and pgAdmin."
    }

    if ($ResetDevData) {
        Reset-DevBusinessData
    }

    $originalEnvironment = $env:ASPNETCORE_ENVIRONMENT
    $env:ASPNETCORE_ENVIRONMENT = "Development"
    dotnet run --project "$root/backend/src/G54.DbMigrator/G54.DbMigrator.csproj"
    $env:ASPNETCORE_ENVIRONMENT = $originalEnvironment
    if ($LASTEXITCODE -ne 0) {
        throw ("Database migration failed. Native API and frontend were not started. " +
            "If the error is about target sums or other sample data after pulling a newer seed, " +
            "the local database still holds data from an older seed: run '.\run.ps1 -ResetDevData' " +
            "(development only, it wipes the sample business data and reseeds it).")
    }
} else {
    Write-Warning "Docker is unavailable. PostgreSQL, Redis, pgAdmin, and DbMigrator were skipped."
}

$powerShell = (Get-Process -Id $PID).Path
$apiRunner = Join-Path $root "run-api.ps1"
$frontendRunner = Join-Path $root "run-frontend.ps1"

$apiAlreadyRunning = Test-Endpoint -Uri $apiUrl
$frontendAlreadyRunning = Test-Endpoint -Uri $frontendUrl

if (-not $apiAlreadyRunning -and (Get-Command Get-NetTCPConnection -ErrorAction SilentlyContinue)) {
    $apiListener = Get-NetTCPConnection -LocalPort 5000 -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($apiListener) {
        $process = Get-CimInstance Win32_Process -Filter "ProcessId = $($apiListener.OwningProcess)" -ErrorAction SilentlyContinue
        $processDescription = if ($process) { "$($process.Name) (PID $($process.ProcessId))" } else { "PID $($apiListener.OwningProcess)" }
        throw "Cannot start the native API because port 5000 is in use by $processDescription, but $apiUrl is not responding. Free port 5000 and run .\run.ps1 again."
    }
}

if (-not $frontendAlreadyRunning -and (Get-Command Get-NetTCPConnection -ErrorAction SilentlyContinue)) {
    $frontendListener = Get-NetTCPConnection -LocalPort 4200 -State Listen -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($frontendListener) {
        $process = Get-CimInstance Win32_Process -Filter "ProcessId = $($frontendListener.OwningProcess)" -ErrorAction SilentlyContinue
        $processDescription = if ($process) { "$($process.Name) (PID $($process.ProcessId))" } else { "PID $($frontendListener.OwningProcess)" }
        $frontendPath = Join-Path $root "frontend"
        if ($process -and $process.Name -eq "node.exe" `
            -and $process.CommandLine -match [regex]::Escape($frontendPath) `
            -and $process.CommandLine -match 'ng\.js"?\s+serve\b') {
            Write-Host "The project's Angular dev server is already running ($processDescription). Waiting for its build to respond..."
            Wait-ForEndpoint -Uri $frontendUrl -ServiceName "Frontend" -TimeoutSeconds $FrontendTimeoutSeconds
            $frontendAlreadyRunning = $true
        } else {
            throw "Cannot start the frontend because port 4200 is in use by $processDescription, but $frontendUrl is not responding. Free port 4200 and run .\run.ps1 again."
        }
    }
}

if (-not $apiAlreadyRunning) {
    $apiArguments = @("-NoExit", "-ExecutionPolicy", "Bypass", "-File", "`"$apiRunner`"")
    if ($Date) { $apiArguments += @("-Date", $Date) }
    $apiWindow = Start-Process -FilePath $powerShell `
        -ArgumentList $apiArguments `
        -WorkingDirectory $root `
        -PassThru
    Write-Host "Starting API in PowerShell window (PID $($apiWindow.Id))..."
} else {
    Write-Host "API is already responding at http://localhost:5000."
    if ($Date) { Write-Warning "-Date was not applied to the running API. Close its window and run again." }
}

if (-not $frontendAlreadyRunning) {
    $frontendWindow = Start-Process -FilePath $powerShell `
        -ArgumentList @("-NoExit", "-ExecutionPolicy", "Bypass", "-File", "`"$frontendRunner`"") `
        -WorkingDirectory $root `
        -PassThru
    Write-Host "Starting frontend in PowerShell window (PID $($frontendWindow.Id))..."
} else {
    Write-Host "Frontend is already responding at $frontendUrl."
}

Write-Host "Waiting for the API and frontend to become ready..."
Wait-ForEndpoint -Uri $apiUrl -ServiceName "API" -TimeoutSeconds 240
Write-Host "Frontend dependency installation and the first Angular build may take several minutes (timeout: $FrontendTimeoutSeconds seconds)."
Wait-ForEndpoint -Uri $frontendUrl -ServiceName "Frontend" -TimeoutSeconds $FrontendTimeoutSeconds

Write-Host "G54 development is ready:"
Write-Host "  Frontend: $frontendUrl"
Write-Host "  API:      http://localhost:5000"
Write-Host "  Swagger:  http://localhost:5000/swagger"
Write-Host "  pgAdmin:  http://localhost:5050 (when Docker is available)"
Write-Host "Opening the login page in your browser..."
Start-Process $frontendUrl
Write-Host "Keep the API and frontend PowerShell windows open while using the site."
