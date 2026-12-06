<#
.SYNOPSIS
  One-time developer setup for Accommodation.Api: stores the JWT signing key and the seeded
  test-user passwords in .NET user secrets (never in the repo).

.DESCRIPTION
  Generates a random 64-byte signing key and a random password for each user listed under
  Seed:Users in appsettings.Development.json, writes them with `dotnet user-secrets`, and prints
  the passwords ONCE so you can sign in. Re-run with -Force to rotate everything.
  Passwords are applied only when a user is first created, so after a rotation drop the
  database (`dotnet ef database drop --force`) and start the API to reseed.
#>
param([switch]$Force)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$existing = dotnet user-secrets list 2>$null
if ($existing -match 'Jwt:SigningKey' -and -not $Force) {
    Write-Host 'User secrets already contain Jwt:SigningKey. Re-run with -Force to rotate.' -ForegroundColor Yellow
    exit 0
}

function New-RandomBase64([int]$bytes) {
    $buffer = [byte[]]::new($bytes)
    [System.Security.Cryptography.RandomNumberGenerator]::Fill($buffer)
    [Convert]::ToBase64String($buffer)
}

dotnet user-secrets init | Out-Null
dotnet user-secrets set 'Jwt:SigningKey' (New-RandomBase64 64) | Out-Null
Write-Host 'Jwt:SigningKey set.'

$settings = Get-Content 'appsettings.Development.json' -Raw | ConvertFrom-Json
$i = 0
Write-Host "`nTest accounts (shown once; stored in user secrets):"
foreach ($user in $settings.Seed.Users) {
    $password = (New-RandomBase64 18) -replace '[+/=]', 'a'
    dotnet user-secrets set "Seed:Users:$($i):Password" $password | Out-Null
    Write-Host ("  {0,-8} {1,-26} {2}" -f $user.EmployeeNumber, $user.Email, $password)
    $i++
}
Write-Host "`nIf the database already exists, reseed it: dotnet ef database drop --force, then dotnet run."
