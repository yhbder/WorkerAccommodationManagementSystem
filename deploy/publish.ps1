<#
.SYNOPSIS
  Publishes Accommodation.Api and Accommodation.Web (Release, framework-dependent) for one environment,
  Staging or Production, into a folder of its own.

.DESCRIPTION
  Produces two deployable folders per environment:
    <Output>/staging/api, <Output>/staging/web           (-Environment Staging)
    <Output>/production/api, <Output>/production/web     (-Environment Production)
  The generated IIS web.config of each app sets ASPNETCORE_ENVIRONMENT to the chosen environment
  (Kestrel/systemd hosts set the same variable in the service definition).

  Settings per folder:
    appsettings.json                 shared defaults, both environments
    appsettings.Staging.json         Staging folder only (from the repo: demo seed, stub access control, mail pickup)
    appsettings.Production.json      Production folder only when -ApiSettings / -WebSettings is given (the server's
                                     edited copy of deploy/<app>.appsettings.Production.example.json); otherwise
                                     copy it next to the app on the server
    appsettings.Development.json     never shipped
  Secrets (connection string, JWT key, passwords, vendor keys) are environment variables on the server; nothing in
  this script reads or writes a secret.

  Production is refused, and its folder removed, when the published settings would seed demo data
  (Seed:DemoData) or accept any MFA code (Auth:MfaAcceptAnyCode). The API refuses both at startup as well.

  Promotion: -PromoteFrom <staging root> copies a Staging publish (the build that passed UAT) into the Production
  folder unchanged, drops appsettings.Staging.json and rewrites ASPNETCORE_ENVIRONMENT; nothing is rebuilt.

.PARAMETER Environment
  Staging or Production. Required.

.PARAMETER Runtime
  Target runtime identifier. Default win-x64; use linux-x64 for a Linux host behind Nginx.

.PARAMETER Output
  Root output folder. Default <repo>/artifacts/publish; the environment's subfolder is created under it.

.PARAMETER ApiSettings
  Optional path of the API's appsettings.<Environment>.json to ship (replaces the repo's copy for Staging).

.PARAMETER WebSettings
  Optional path of the web app's appsettings.<Environment>.json to ship (replaces the repo's copy for Staging).

.PARAMETER PromoteFrom
  Production only: the root of an existing Staging publish (the folder holding api/ and web/).

.PARAMETER ArtifactsPath
  Optional dotnet --artifacts-path for the intermediate build output, so the publish does not share obj/ and bin/
  with a build running in the same checkout.

.EXAMPLE
  ./deploy/publish.ps1 -Environment Staging
  ./deploy/publish.ps1 -Environment Production -ApiSettings D:\cfg\api.appsettings.Production.json -WebSettings D:\cfg\web.appsettings.Production.json
  ./deploy/publish.ps1 -Environment Production -PromoteFrom .\artifacts\publish\staging
#>
param(
    [Parameter(Mandatory)][ValidateSet('Staging', 'Production')][string]$Environment,
    [string]$Runtime = 'win-x64',
    [string]$Output = '',
    [string]$ApiSettings = '',
    [string]$WebSettings = '',
    [string]$PromoteFrom = '',
    [string]$ArtifactsPath = ''
)

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '..')
if (-not $Output) { $Output = Join-Path $repo 'artifacts/publish' }
$envRoot = Join-Path $Output $Environment.ToLowerInvariant()
if ($PromoteFrom -and $Environment -ne 'Production') { throw '-PromoteFrom promotes a Staging publish to Production; use it with -Environment Production.' }

$projects = @(
    @{ Name = 'api'; Dir = 'src/Accommodation.Api'; Project = 'Accommodation.Api.csproj'; Settings = $ApiSettings },
    @{ Name = 'web'; Dir = 'src/Accommodation.Web'; Project = 'Accommodation.Web.csproj'; Settings = $WebSettings }
)

# Effective value of a setting across appsettings files, later files winning (same order as ASP.NET Core).
function Get-Setting([string[]]$Files, [string[]]$Path) {
    $value = $null
    foreach ($f in $Files) {
        if (-not (Test-Path $f)) { continue }
        $node = Get-Content $f -Raw | ConvertFrom-Json
        foreach ($part in $Path) {
            if ($null -eq $node -or -not ($node.PSObject.Properties.Name -contains $part)) { $node = $null; break }
            $node = $node.$part
        }
        if ($null -ne $node) { $value = $node }
    }
    return $value
}

# Production must not seed demo data or accept any MFA code. Returns the reasons it would.
function Test-ProductionSettings([string[]]$Files) {
    $problems = @()
    foreach ($key in @('Seed:DemoData', 'Auth:MfaAcceptAnyCode')) {
        $v = Get-Setting $Files ($key -split ':')
        if ($null -ne $v -and "$v" -eq 'True') { $problems += "$key is true" }
    }
    return $problems
}

function Get-SettingsFiles([string]$Folder) {
    @('appsettings.json', "appsettings.$Environment.json") | ForEach-Object { Join-Path $Folder $_ }
}

# Before building: the API settings that would be published (repo defaults + the Production file, if any).
if ($Environment -eq 'Production' -and -not $PromoteFrom) {
    $apiDir = Join-Path $repo 'src/Accommodation.Api'
    $prodFile = if ($ApiSettings) { $ApiSettings } else { Join-Path $apiDir 'appsettings.Production.json' }
    $problems = Test-ProductionSettings @((Join-Path $apiDir 'appsettings.json'), $prodFile)
    if ($problems) { throw "Refusing to publish Production: $($problems -join '; ') in the API settings. Demo data and MFA bypass belong to Staging/Development." }
}

if (Test-Path $envRoot) { Remove-Item $envRoot -Recurse -Force }

foreach ($p in $projects) {
    $out = Join-Path $envRoot $p.Name
    if ($PromoteFrom) {
        $from = Join-Path $PromoteFrom $p.Name
        if (-not (Test-Path (Join-Path $from 'appsettings.Staging.json'))) { throw "$from is not a Staging publish (no appsettings.Staging.json)." }
        Write-Host "Promoting $($p.Name): $from -> $out" -ForegroundColor Cyan
        New-Item -ItemType Directory -Force $out | Out-Null
        Copy-Item (Join-Path $from '*') $out -Recurse -Force
    }
    else {
        Write-Host "Publishing $($p.Name) ($Environment) -> $out" -ForegroundColor Cyan
        # EnvironmentName makes the Web SDK write ASPNETCORE_ENVIRONMENT into the generated web.config.
        $extra = if ($ArtifactsPath) { @('--artifacts-path', $ArtifactsPath) } else { @() }
        dotnet publish (Join-Path $repo (Join-Path $p.Dir $p.Project)) `
            --configuration Release `
            --runtime $Runtime `
            --self-contained false `
            --output $out `
            -p:EnvironmentName=$Environment `
            @extra -nologo -v q
        if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed for $($p.Name)" }
    }

    # Development settings never ship; Staging settings ship only to Staging, so a production server switched to
    # Staging by mistake cannot pick up the demo seed.
    Remove-Item (Join-Path $out 'appsettings.Development.json') -ErrorAction SilentlyContinue
    if ($Environment -ne 'Staging') { Remove-Item (Join-Path $out 'appsettings.Staging.json') -ErrorAction SilentlyContinue }
    if ($p.Settings) { Copy-Item $p.Settings (Join-Path $out "appsettings.$Environment.json") -Force }

    # IIS: the environment lives in web.config. Set it explicitly (also after a promotion, which copied Staging's).
    $webConfig = Join-Path $out 'web.config'
    if (Test-Path $webConfig) {
        [xml]$xml = Get-Content $webConfig -Raw
        $aspNetCore = $xml.SelectSingleNode('//aspNetCore')
        if ($aspNetCore) {
            $vars = $aspNetCore.SelectSingleNode('environmentVariables')
            if (-not $vars) { $vars = $aspNetCore.AppendChild($xml.CreateElement('environmentVariables')) }
            $var = $vars.SelectSingleNode("environmentVariable[@name='ASPNETCORE_ENVIRONMENT']")
            if (-not $var) {
                $var = $vars.AppendChild($xml.CreateElement('environmentVariable'))
                $var.SetAttribute('name', 'ASPNETCORE_ENVIRONMENT')
            }
            $var.SetAttribute('value', $Environment)
            $xml.Save($webConfig)
        }
    }
}

# After publishing: check what actually ships.
if ($Environment -eq 'Production') {
    $problems = Test-ProductionSettings (Get-SettingsFiles (Join-Path $envRoot 'api'))
    if ($problems) {
        Remove-Item $envRoot -Recurse -Force
        throw "Refusing to publish Production: $($problems -join '; ') in the published API settings. The folder was removed."
    }
}

$dll = Join-Path $envRoot 'api/Accommodation.Api.dll'
$version = if (Test-Path $dll) { (Get-Item $dll).VersionInfo.ProductVersion } else { '?' }
Write-Host "`nDone: $envRoot (ASPNETCORE_ENVIRONMENT=$Environment in web.config; build $version)." -ForegroundColor Green
if ($Environment -eq 'Production' -and -not ($ApiSettings -and $WebSettings) -and -not $PromoteFrom) {
    Write-Host 'Next: copy deploy/<app>.appsettings.Production.example.json to each folder as appsettings.Production.json (edited for the host).'
}
if ($PromoteFrom) { Write-Host 'Promoted: copy the servers'' appsettings.Production.json next to each app (or pass -ApiSettings/-WebSettings).' }
Write-Host 'Then set the environment variables listed in README.md (Deployment) on both sites.'
