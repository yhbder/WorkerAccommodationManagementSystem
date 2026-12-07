<#
.SYNOPSIS
  Publishes Accommodation.Api and Accommodation.Web (Release, framework-dependent) into artifacts/publish.

.DESCRIPTION
  Produces two deployable folders:
    artifacts/publish/api   -> copy to the API site (IIS: web.config is generated; Kestrel: dotnet Accommodation.Api.dll)
    artifacts/publish/web   -> copy to the web site
  Then drop an appsettings.Production.json next to each (templates: deploy/*.appsettings.Production.example.json)
  and supply secrets through environment variables. Nothing in this script reads or writes a secret.

.PARAMETER Runtime
  Target runtime identifier. Default win-x64; use linux-x64 for a Linux host behind Nginx.

.PARAMETER Output
  Root output folder. Default <repo>/artifacts/publish.

.EXAMPLE
  ./deploy/publish.ps1
  ./deploy/publish.ps1 -Runtime linux-x64 -Output C:\drops\accommodation
#>
param(
    [string]$Runtime = 'win-x64',
    [string]$Output = ''
)

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '..')
if (-not $Output) { $Output = Join-Path $repo 'artifacts/publish' }

$projects = @(
    @{ Name = 'api'; Path = 'src/Accommodation.Api/Accommodation.Api.csproj' },
    @{ Name = 'web'; Path = 'src/Accommodation.Web/Accommodation.Web.csproj' }
)

foreach ($p in $projects) {
    $out = Join-Path $Output $p.Name
    Write-Host "Publishing $($p.Name) -> $out" -ForegroundColor Cyan
    dotnet publish (Join-Path $repo $p.Path) `
        --configuration Release `
        --runtime $Runtime `
        --self-contained false `
        --output $out `
        -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $($p.Name)" }

    # Development settings never ship; production settings are added on the server from the deploy/ templates.
    Remove-Item (Join-Path $out 'appsettings.Development.json') -ErrorAction SilentlyContinue
}

Write-Host "`nDone. Next: copy deploy/<app>.appsettings.Production.example.json to each folder as appsettings.Production.json," -ForegroundColor Green
Write-Host "set ASPNETCORE_ENVIRONMENT=Production and the environment variables listed in README.md (Deployment)."
