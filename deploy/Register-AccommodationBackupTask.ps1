<#
.SYNOPSIS
  Registers (or removes) the Windows Task Scheduler jobs that run Backup-Accommodation.ps1: a daily full backup
  and, optionally, a transaction-log backup every N minutes.

.DESCRIPTION
  Creates "<TaskName>" (daily at -At) and, when -LogEveryMinutes is given, "<TaskName> (log)" that calls the
  backup script with -LogOnly on a repeating trigger. Both tasks call

    pwsh.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File <deploy>\Backup-Accommodation.ps1 <parameters>

  The parameters are written into the task definition in clear (instance name, database, folders): none of them is
  a secret. No password is taken or stored: the task runs as -RunAs with the chosen -LogonType and authenticates to
  SQL Server with Windows authentication. The account needs db_backupoperator (or sysadmin) on the database, read
  access to the attachments folders and write access to the backup root; see docs/backup-restore.md.

  Run this script in an elevated PowerShell on the server that hosts SQL Server (or that can reach it and the
  backup share). Re-running it replaces the existing tasks of the same names.

.PARAMETER TaskName
  Name of the daily task. Default "Accommodation backup".

.PARAMETER At
  Daily start time, HH:mm, local time. Default 02:00.

.PARAMETER LogEveryMinutes
  Register the second task with -LogOnly every N minutes (FULL recovery model only). 0 = none. Default 0.

.PARAMETER RunAs
  Account the tasks run as, e.g. CPC\svc-accommodation-backup, a gMSA (CPC\gmsa-backup$) or
  "NT AUTHORITY\SYSTEM". Default: the current user.

.PARAMETER LogonType
  S4U (default: runs whether the account is logged on or not, no stored password, no access to network shares),
  ServiceAccount (SYSTEM, a virtual account or a gMSA; needed for UNC backup roots), or Interactive (only while
  the account is logged on; for tests).

.PARAMETER ScriptPath
  Backup-Accommodation.ps1 to call. Default: the one next to this script.

.PARAMETER ServerInstance, Database, BackupRoot, AttachmentsPath, RetentionDays, WithLog, ZipAttachments
  Passed through to Backup-Accommodation.ps1 (same environment-variable fallbacks for the first four, but the
  resolved values are written into the task so it does not depend on the scheduler's environment).

.PARAMETER Unregister
  Remove "<TaskName>" and "<TaskName> (log)" and exit.

.EXAMPLE
  ./deploy/Register-AccommodationBackupTask.ps1 -At 02:00 -RunAs 'CPC\svc-accommodation-backup' `
      -ServerInstance 'SQLHOST\ACCOMMODATION' -Database CpcAccommodation -BackupRoot 'D:\Backups\Accommodation' `
      -AttachmentsPath 'D:\CpcAccommodation\attachments' -RetentionDays 14 -WithLog -LogEveryMinutes 15

.EXAMPLE
  ./deploy/Register-AccommodationBackupTask.ps1 -Unregister
#>
[CmdletBinding()]
param(
    [string]$TaskName = 'Accommodation backup',
    [ValidatePattern('^\d{2}:\d{2}$')]
    [string]$At = '02:00',
    [ValidateRange(0, 1440)]
    [int]$LogEveryMinutes = 0,
    [string]$RunAs = "$env:USERDOMAIN\$env:USERNAME",
    [ValidateSet('S4U', 'ServiceAccount', 'Interactive')]
    [string]$LogonType = 'S4U',
    [string]$ScriptPath = (Join-Path $PSScriptRoot 'Backup-Accommodation.ps1'),
    [string]$ServerInstance = $env:ACCOMMODATION_SQL_SERVER,
    [string]$Database = $(if ($env:ACCOMMODATION_SQL_DATABASE) { $env:ACCOMMODATION_SQL_DATABASE } else { 'CpcAccommodation' }),
    [string]$BackupRoot = $env:ACCOMMODATION_BACKUP_ROOT,
    [string]$AttachmentsPath = $env:ACCOMMODATION_ATTACHMENTS_PATH,
    [int]$RetentionDays = 14,
    [switch]$WithLog,
    [switch]$ZipAttachments,
    [switch]$Unregister
)

$ErrorActionPreference = 'Stop'
$logTaskName = "$TaskName (log)"

if ($Unregister) {
    foreach ($name in $TaskName, $logTaskName) {
        if (Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue) {
            Unregister-ScheduledTask -TaskName $name -Confirm:$false
            Write-Host "Removed task '$name'."
        }
        else { Write-Host "Task '$name' was not registered." }
    }
    exit 0
}

if (-not $ServerInstance) { throw 'ServerInstance is required (parameter or ACCOMMODATION_SQL_SERVER).' }
if (-not $BackupRoot) { throw 'BackupRoot is required (parameter or ACCOMMODATION_BACKUP_ROOT).' }
if (-not $AttachmentsPath) { throw 'AttachmentsPath is required (parameter or ACCOMMODATION_ATTACHMENTS_PATH).' }
if (-not (Test-Path -LiteralPath $ScriptPath -PathType Leaf)) { throw "Backup script not found at '$ScriptPath'." }
$ScriptPath = (Resolve-Path -LiteralPath $ScriptPath).Path

$pwsh = (Get-Command pwsh.exe -ErrorAction SilentlyContinue).Source
if (-not $pwsh) { throw 'pwsh.exe (PowerShell 7) was not found on the PATH; install it on the server or pass its folder on the PATH.' }

function Quote([string]$value) { return '"' + $value.TrimEnd('\') + '"' }

$common = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File $(Quote $ScriptPath) " +
          "-ServerInstance $(Quote $ServerInstance) -Database $(Quote $Database) -BackupRoot $(Quote $BackupRoot) " +
          "-AttachmentsPath $(Quote $AttachmentsPath)"
$fullArgs = "$common -RetentionDays $RetentionDays"
if ($WithLog) { $fullArgs += ' -WithLog' }
if ($ZipAttachments) { $fullArgs += ' -ZipAttachments' }
$logArgs = "$common -LogOnly"

$principal = New-ScheduledTaskPrincipal -UserId $RunAs -LogonType $LogonType -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew `
    -ExecutionTimeLimit (New-TimeSpan -Hours 6) -RestartCount 1 -RestartInterval (New-TimeSpan -Minutes 30)

$dailyAt = [datetime]::ParseExact($At, 'HH:mm', [cultureinfo]::InvariantCulture)
$dailyTrigger = New-ScheduledTaskTrigger -Daily -At $dailyAt
$dailyAction = New-ScheduledTaskAction -Execute $pwsh -Argument $fullArgs -WorkingDirectory (Split-Path $ScriptPath -Parent)
Register-ScheduledTask -TaskName $TaskName -Action $dailyAction -Trigger $dailyTrigger -Principal $principal -Settings $settings `
    -Description "Daily full backup of the Accommodation database [$Database] and its attachments to $BackupRoot (Backup-Accommodation.ps1)." -Force | Out-Null
Write-Host "Registered '$TaskName': daily at $At as $RunAs ($LogonType)" -ForegroundColor Green
Write-Host "  $pwsh $fullArgs"

if ($LogEveryMinutes -gt 0) {
    $logTrigger = New-ScheduledTaskTrigger -Once -At $dailyAt.Date -RepetitionInterval (New-TimeSpan -Minutes $LogEveryMinutes)
    $logSettings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Hours 1)
    $logAction = New-ScheduledTaskAction -Execute $pwsh -Argument $logArgs -WorkingDirectory (Split-Path $ScriptPath -Parent)
    Register-ScheduledTask -TaskName $logTaskName -Action $logAction -Trigger $logTrigger -Principal $principal -Settings $logSettings `
        -Description "Transaction-log backup of [$Database] every $LogEveryMinutes minutes into the newest backup set (FULL recovery model)." -Force | Out-Null
    Write-Host "Registered '$logTaskName': every $LogEveryMinutes minutes as $RunAs ($LogonType)" -ForegroundColor Green
    Write-Host "  $pwsh $logArgs"
}
elseif (Get-ScheduledTask -TaskName $logTaskName -ErrorAction SilentlyContinue) {
    Unregister-ScheduledTask -TaskName $logTaskName -Confirm:$false
    Write-Host "Removed '$logTaskName' (no -LogEveryMinutes given)."
}

Write-Host "`nCheck with: Get-ScheduledTaskInfo -TaskName '$TaskName'   and the backup.log in $BackupRoot after the first run."
