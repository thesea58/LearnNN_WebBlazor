<#
.SYNOPSIS
    Build & publish NihongoWeb (Blazor WebAssembly) ra thu muc tinh va dong goi chuan Cloudflare CLI (cf) Build Output.
.EXAMPLE
    .\deploy-cloudflare.ps1
    .\deploy-cloudflare.ps1 -SkipBuild -DryRun
    .\deploy-cloudflare.ps1 -Deploy -WorkerName "nihongo-web"
#>
param(
    [switch]$Deploy,
    [switch]$DryRun,
    [switch]$SkipBuild,
    [string]$WorkerName = "nihongo-web"
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$publishDir = Join-Path $scriptDir "publish"
$distDir = Join-Path $publishDir "wwwroot"
$cfOutputRoot = Join-Path $scriptDir ".cloudflare\output\v0"
$cfWorkerDir = Join-Path $cfOutputRoot "workers\default"
$cfAssetsDir = Join-Path $cfWorkerDir "assets"

if (-not $SkipBuild) {
    Write-Host "==> 1. Cleaning previous publish output..." -ForegroundColor Cyan
    if (Test-Path $publishDir) {
        Remove-Item -Recurse -Force $publishDir
    }

    Write-Host "==> 2. Publishing NihongoWeb (Release)..." -ForegroundColor Cyan
    dotnet publish (Join-Path $scriptDir "NihongoWeb.csproj") -c Release -o $publishDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }
}

if (-not (Test-Path $distDir)) {
    throw "Khong tim thay thu muc $distDir. Hay chay lai khong dung -SkipBuild."
}

Write-Host "==> 3. Preparing Cloudflare SPA fallback (404.html) & cf Build Output (.cloudflare\output)..." -ForegroundColor Cyan
Copy-Item (Join-Path $distDir "index.html") (Join-Path $distDir "404.html") -Force

if (Test-Path $cfOutputRoot) {
    Remove-Item -Recurse -Force $cfOutputRoot
}
New-Item -ItemType Directory -Force -Path $cfAssetsDir | Out-Null

# Copy static assets into cf Build Output; remove _redirects because Workers Static Assets uses notFoundHandling: single-page-application
Copy-Item -Path (Join-Path $distDir "*") -Destination $cfAssetsDir -Recurse -Force
$cfRedirects = Join-Path $cfAssetsDir "_redirects"
if (Test-Path $cfRedirects) {
    Remove-Item -Force $cfRedirects
}

$rootConfig = @{
    buildContext = @{
        isPreview = $false
    }
} | ConvertTo-Json -Depth 5

$workerConfig = @{
    name              = $WorkerName
    compatibilityDate = "2026-12-03"
    assets            = @{
        htmlHandling     = "auto-trailing-slash"
        notFoundHandling = "single-page-application"
    }
} | ConvertTo-Json -Depth 5

[System.IO.File]::WriteAllText((Join-Path $cfOutputRoot "config.json"), $rootConfig, [System.Text.UTF8Encoding]::new($false))
[System.IO.File]::WriteAllText((Join-Path $cfWorkerDir "worker.config.json"), $workerConfig, [System.Text.UTF8Encoding]::new($false))

Write-Host ""
Write-Host "Dong goi thanh cong!" -ForegroundColor Green
Write-Host "  - Static files (Pages/Upload): $distDir" -ForegroundColor Yellow
Write-Host "  - Cloudflare CLI Build Output: $cfOutputRoot" -ForegroundColor Yellow

if ($DryRun) {
    Write-Host ""
    Write-Host "==> 4. Running cf deploy --prebuilt --dry-run..." -ForegroundColor Cyan
    Push-Location $scriptDir
    try {
        cf deploy --prebuilt --dry-run
    }
    finally {
        Pop-Location
    }
}
elseif ($Deploy) {
    Write-Host ""
    Write-Host "==> 4. Deploying to Cloudflare Workers Static Assets via cf CLI..." -ForegroundColor Cyan
    Push-Location $scriptDir
    try {
        cf deploy --prebuilt
    }
    finally {
        Pop-Location
    }
}
else {
    Write-Host ""
    Write-Host "Buoc tiep theo de deploy bang Cloudflare CLI (cf):" -ForegroundColor Cyan
    Write-Host "  1) Dang nhap 1 lan:  cf auth login"
    Write-Host "  2) Deploy ngay:      .\deploy-cloudflare.ps1 -SkipBuild -Deploy"
}
