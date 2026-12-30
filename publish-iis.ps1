<#
.SYNOPSIS
Publishes MagizinePublic.Api and MagizineAdmin.Api for IIS hosting and prepares the shared
external Config and SharedUploads directories without overwriting existing server secrets.

.EXAMPLE
powershell -ExecutionPolicy Bypass -File .\publish-iis.ps1 -Stage netbird
#>
param(
    [string]$OutputRoot = "C:\Sites\Magizine",
    [string]$DataRoot = "C:\MagizineData",
    [ValidateSet("dev", "netbird", "prod")]
    [string]$Stage = "netbird",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$publicOut = Join-Path $OutputRoot "PublicApi"
$adminOut = Join-Path $OutputRoot "AdminApi"
$configOut = Join-Path $DataRoot "Config"
$uploadsOut = Join-Path $DataRoot "SharedUploads"

Write-Host "Publishing MagizinePublic.Api -> $publicOut ($Configuration)" -ForegroundColor Cyan
dotnet publish (Join-Path $scriptRoot "MagizinePublic.Api\MagizinePublic.Api.csproj") -c $Configuration -o $publicOut
if ($LASTEXITCODE -ne 0) { throw "MagizinePublic.Api publish failed." }

Write-Host "Publishing MagizineAdmin.Api -> $adminOut ($Configuration)" -ForegroundColor Cyan
dotnet publish (Join-Path $scriptRoot "MagizineAdmin.Api\MagizineAdmin.Api.csproj") -c $Configuration -o $adminOut
if ($LASTEXITCODE -ne 0) { throw "MagizineAdmin.Api publish failed." }

New-Item -ItemType Directory -Force -Path $configOut | Out-Null
New-Item -ItemType Directory -Force -Path $uploadsOut | Out-Null

# Sync non-secret tracked stage templates into $configOut.
$sourceConfigDir = Join-Path $scriptRoot "Config"
$trackedTemplates = @(
    "magizine-setting-dev.json",
    "magizine-setting-netbird.json",
    "magizine-setting-prod.json",
    "magizine-setting.local.example.json"
)
foreach ($fileName in $trackedTemplates) {
    Copy-Item -Path (Join-Path $sourceConfigDir $fileName) -Destination (Join-Path $configOut $fileName) -Force
}

# Create Config/appsettings.json with the selected stage ONLY if not already present on the server.
$targetBaseConfig = Join-Path $configOut "appsettings.json"
if (-not (Test-Path $targetBaseConfig)) {
    $baseJson = Get-Content -Path (Join-Path $sourceConfigDir "appsettings.json") -Raw | ConvertFrom-Json
    $baseJson.Stage = $Stage
    $baseJson | ConvertTo-Json -Depth 10 | Set-Content -Path $targetBaseConfig -Encoding UTF8
    Write-Host "Created $targetBaseConfig with Stage='$Stage'" -ForegroundColor Green
} else {
    Write-Host "Kept existing $targetBaseConfig untouched." -ForegroundColor Yellow
}

$localSecretsFile = Join-Path $configOut "magizine-setting-$Stage.local.json"
Write-Host ""
Write-Host "Publish complete!" -ForegroundColor Green
Write-Host "  Public API : $publicOut"
Write-Host "  Admin API  : $adminOut"
Write-Host "  Config Dir : $configOut"
Write-Host "  Uploads    : $uploadsOut"
Write-Host ""
Write-Host "IIS Setup Checklist:" -ForegroundColor Cyan
Write-Host "  1. Create 2 IIS Sites with 'No Managed Code' AppPools:"
Write-Host "       - MagizinePublicApi -> $publicOut (e.g. HTTP :5080)"
Write-Host "       - MagizineAdminApi  -> $adminOut  (e.g. HTTP :5024)"
Write-Host "  2. Set Machine/AppPool env var: MAGIZINE_CONFIG_DIR=$configOut"
Write-Host "     (Optional override: MAGIZINE_STAGE=$Stage)"
Write-Host "  3. Grant IIS AppPool identities Modify permissions on: $uploadsOut"
Write-Host "     and Read permissions on: $configOut"
if (-not (Test-Path $localSecretsFile)) {
    Write-Host "  4. Copy $configOut\magizine-setting.local.example.json -> $localSecretsFile" -ForegroundColor Yellow
    Write-Host "     and fill ConnectionStrings, AppUrls, Email SMTP, PublicApi/AdminApi Cors & distinct Jwt:Key values." -ForegroundColor Yellow
} else {
    Write-Host "  4. Existing $localSecretsFile preserved untouched." -ForegroundColor Green
}
