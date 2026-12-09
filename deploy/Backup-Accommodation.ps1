<#
.SYNOPSIS
  Takes one backup set of the Workers' Accommodation Management System: the SQL Server database plus the
  attachments folders, verifies it, applies retention and writes one log line. Exits non-zero on any failure.

.DESCRIPTION
  One run produces one dated set folder under -BackupRoot:

    <BackupRoot>\<Database>_yyyyMMdd_HHmmss\
        <Database>.bak                         full database backup (CHECKSUM, INIT; COMPRESSION where the edition allows it)
        <Database>_log_yyyyMMdd_HHmmss.trn     transaction-log backup(s) (-WithLog on a FULL recovery model, and every -LogOnly run)
        attachments\  | attachments.zip        copy of the public attachments folder (photos)
        attachments-private\ | attachments-private.zip
                                               copy of the private sibling "<AttachmentsPath>-private" (worker documents), when it exists
        manifest.json                          what the set holds, sizes and timings
    <BackupRoot>\backup.log                    one line per run: OK or FAIL, sizes, duration

  Every database backup is checked with RESTORE VERIFYONLY ... WITH CHECKSUM before the run counts as successful.
  The attachments copy is checked by file count and total bytes against the source (or zip entry count).
  Retention deletes set folders older than -RetentionDays, and only after a successful backup, so a failing
  night never erodes the sets that still exist. Nothing but folders named <Database>_yyyyMMdd_HHmmss is touched.

  Authentication is Windows integrated only; the script never takes or stores a password. The account that runs
  it (interactively or as the Task Scheduler principal) needs:
    - db_backupoperator on the database (or sysadmin) and the public server role,
    - read access to the attachments folders,
    - write access to -BackupRoot.
  SQL Server writes the .bak/.trn itself, so -BackupRoot must be a path the SQL Server service can reach too:
  a local folder when SQL Server runs on this machine, otherwise a UNC share both accounts can write to.

.PARAMETER ServerInstance
  SQL Server instance, e.g. SQLHOST\ACCOMMODATION or (localdb)\MSSQLLocalDB. Default: $env:ACCOMMODATION_SQL_SERVER.

.PARAMETER Database
  Database name. Default: $env:ACCOMMODATION_SQL_DATABASE, else CpcAccommodation.

.PARAMETER BackupRoot
  Folder that receives the set folders and backup.log. Default: $env:ACCOMMODATION_BACKUP_ROOT.

.PARAMETER AttachmentsPath
  The API's Attachments:RootPath (environment variable Attachments__RootPath). Its sibling
  "<AttachmentsPath>-private" is included automatically when present. Default: $env:ACCOMMODATION_ATTACHMENTS_PATH.
  Pass -SkipAttachments to back up the database only.

.PARAMETER RetentionDays
  Sets older than this many days are deleted after a successful full backup. Default 14. 0 keeps everything.

.PARAMETER WithLog
  Also take a transaction-log backup right after the full backup (only when the recovery model is FULL;
  otherwise a warning is written and the step is skipped).

.PARAMETER LogOnly
  Take only a transaction-log backup into the newest existing set folder (for a 15-minute schedule on a
  FULL recovery model). No attachments copy, no retention. Fails when there is no set to add to.

.PARAMETER ZipAttachments
  Store the attachments as attachments.zip / attachments-private.zip (Compress-Archive) instead of a folder copy.

.PARAMETER CopyTool
  Auto (robocopy when available, else Copy-Item), Robocopy or CopyItem. Folder copies only.

.PARAMETER SkipAttachments
  Database only.

.EXAMPLE
  ./deploy/Backup-Accommodation.ps1 -ServerInstance 'SQLHOST\ACCOMMODATION' -Database CpcAccommodation `
      -BackupRoot 'D:\Backups\Accommodation' -AttachmentsPath 'D:\CpcAccommodation\attachments' -RetentionDays 14 -WithLog

.EXAMPLE
  # every 15 minutes on a FULL recovery model, between the nightly full backups
  ./deploy/Backup-Accommodation.ps1 -LogOnly

.NOTES
  Exit codes: 0 success, 1 any failure (the FAIL line in backup.log carries the message).
#>
[CmdletBinding()]
param(
    [string]$ServerInstance = $env:ACCOMMODATION_SQL_SERVER,
    [string]$Database = $(if ($env:ACCOMMODATION_SQL_DATABASE) { $env:ACCOMMODATION_SQL_DATABASE } else { 'CpcAccommodation' }),
    [string]$BackupRoot = $env:ACCOMMODATION_BACKUP_ROOT,
    [string]$AttachmentsPath = $env:ACCOMMODATION_ATTACHMENTS_PATH,
    [ValidateRange(0, 3650)]
    [int]$RetentionDays = 14,
    [switch]$WithLog,
    [switch]$LogOnly,
    [switch]$ZipAttachments,
    [ValidateSet('Auto', 'Robocopy', 'CopyItem')]
    [string]$CopyTool = 'Auto',
    [switch]$SkipAttachments
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2
Add-Type -AssemblyName System.Data.SqlClient

# ---------------------------------------------------------------------------------------------------------------
# Helpers
# ---------------------------------------------------------------------------------------------------------------

function Format-Size([long]$bytes) {
    if ($bytes -ge 1GB) { return ('{0:N2} GB' -f ($bytes / 1GB)) }
    if ($bytes -ge 1MB) { return ('{0:N1} MB' -f ($bytes / 1MB)) }
    if ($bytes -ge 1KB) { return ('{0:N0} KB' -f ($bytes / 1KB)) }
    return "$bytes B"
}

function Quote-Identifier([string]$name) {
    if ($name -notmatch '^[\w\-\. ]{1,128}$') { throw "Unsupported database name '$name'." }
    return '[' + $name.Replace(']', ']]') + ']'
}

function Open-Sql([string]$instance) {
    $builder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
    $builder['Data Source'] = $instance
    $builder['Initial Catalog'] = 'master'
    $builder['Integrated Security'] = $true
    $builder['TrustServerCertificate'] = $true
    $builder['Connect Timeout'] = 30
    $builder['Application Name'] = 'Accommodation backup'
    $conn = New-Object System.Data.SqlClient.SqlConnection $builder.ConnectionString
    $conn.add_InfoMessage([System.Data.SqlClient.SqlInfoMessageEventHandler] {
        param($sender, $e)
        foreach ($line in ($e.Message -split "`r?`n")) { if ($line.Trim()) { Write-Verbose "  SQL: $($line.Trim())" } }
    })
    $conn.Open()
    return $conn
}

function Invoke-Sql {
    param(
        [System.Data.SqlClient.SqlConnection]$Connection,
        [string]$Sql,
        [hashtable]$Parameters = @{},
        [int]$TimeoutSeconds = 60,
        [switch]$Scalar
    )
    $cmd = $Connection.CreateCommand()
    $cmd.CommandText = $Sql
    $cmd.CommandTimeout = $TimeoutSeconds
    foreach ($k in $Parameters.Keys) { [void]$cmd.Parameters.AddWithValue($k, $Parameters[$k]) }
    try {
        if ($Scalar) { return $cmd.ExecuteScalar() }
        $table = New-Object System.Data.DataTable
        $adapter = New-Object System.Data.SqlClient.SqlDataAdapter $cmd
        [void]$adapter.Fill($table)
        return , $table   # the comma keeps the DataTable whole; PowerShell would otherwise unroll its rows
    }
    finally { $cmd.Dispose() }
}

function Get-FolderStats([string]$path) {
    $files = @(Get-ChildItem -LiteralPath $path -File -Recurse -Force)
    $bytes = 0L
    foreach ($f in $files) { $bytes += $f.Length }
    return [pscustomobject]@{ Files = $files.Count; Bytes = $bytes }
}

function Copy-Folder([string]$source, [string]$destination, [string]$tool) {
    $useRobocopy = switch ($tool) {
        'Robocopy' { $true }
        'CopyItem' { $false }
        default    { [bool](Get-Command robocopy.exe -ErrorAction SilentlyContinue) }
    }
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    if ($useRobocopy) {
        # /E all sub-folders, /R:2 /W:5 short retries, quiet output; exit codes below 8 mean success.
        $output = & robocopy.exe $source $destination /E /R:2 /W:5 /NFL /NDL /NJH /NJS /NP /NC /NS
        if ($LASTEXITCODE -ge 8) { throw "robocopy failed with exit code $LASTEXITCODE copying '$source': $($output -join ' ')" }
        $global:LASTEXITCODE = 0
    }
    else {
        Copy-Item -Path (Join-Path $source '*') -Destination $destination -Recurse -Force
    }
}

function Backup-Attachments([string]$source, [string]$setFolder, [string]$name, [bool]$zip, [string]$tool) {
    $stats = Get-FolderStats $source
    if ($zip) {
        $target = Join-Path $setFolder "$name.zip"
        if ($stats.Files -eq 0) {
            # Compress-Archive refuses an empty folder; an empty zip still records "nothing to restore".
            [System.IO.Compression.ZipFile]::Open($target, [System.IO.Compression.ZipArchiveMode]::Create).Dispose()
        }
        else {
            Compress-Archive -Path (Join-Path $source '*') -DestinationPath $target -CompressionLevel Optimal -Force
            $archive = [System.IO.Compression.ZipFile]::OpenRead($target)
            try { $entries = @($archive.Entries | Where-Object { -not $_.FullName.EndsWith('/') }).Count } finally { $archive.Dispose() }
            if ($entries -ne $stats.Files) { throw "Zip '$target' holds $entries files, source has $($stats.Files)." }
        }
        $size = (Get-Item -LiteralPath $target).Length
    }
    else {
        $target = Join-Path $setFolder $name
        Copy-Folder -source $source -destination $target -tool $tool
        $copied = Get-FolderStats $target
        if ($copied.Files -ne $stats.Files -or $copied.Bytes -ne $stats.Bytes) {
            throw "Copy of '$source' differs: $($copied.Files) files / $($copied.Bytes) bytes copied, source has $($stats.Files) / $($stats.Bytes)."
        }
        $size = $copied.Bytes
    }
    return [pscustomobject]@{ Name = $name; Target = $target; Files = $stats.Files; SourceBytes = $stats.Bytes; StoredBytes = $size }
}

function Write-RunLog([string]$root, [string]$line) {
    $stamp = (Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz')
    Add-Content -LiteralPath (Join-Path $root 'backup.log') -Value "$stamp $line" -Encoding utf8
}

# ---------------------------------------------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------------------------------------------

$clock = [System.Diagnostics.Stopwatch]::StartNew()
$setFolder = $null
$summary = [ordered]@{}
$conn = $null

try {
    if (-not $ServerInstance) { throw 'ServerInstance is required (parameter or ACCOMMODATION_SQL_SERVER).' }
    if (-not $BackupRoot) { throw 'BackupRoot is required (parameter or ACCOMMODATION_BACKUP_ROOT).' }
    if (-not $SkipAttachments -and -not $LogOnly -and -not $AttachmentsPath) {
        throw 'AttachmentsPath is required (parameter or ACCOMMODATION_ATTACHMENTS_PATH), or pass -SkipAttachments.'
    }
    if ($LogOnly -and $WithLog) { throw '-LogOnly and -WithLog exclude each other.' }
    $dbIdent = Quote-Identifier $Database

    New-Item -ItemType Directory -Path $BackupRoot -Force | Out-Null
    $BackupRoot = (Resolve-Path -LiteralPath $BackupRoot).Path
    $setPattern = '^' + [regex]::Escape($Database) + '_(\d{8}_\d{6})$'
    $retentionPattern = '^' + [regex]::Escape($Database) + '_(\d{8}_\d{6})(\.failed)?$'   # retention also ages out kept partial sets

    Write-Host "Backup of [$Database] on $ServerInstance -> $BackupRoot" -ForegroundColor Cyan
    $conn = Open-Sql $ServerInstance

    $info = Invoke-Sql $conn @"
SELECT CAST(SERVERPROPERTY('EngineEdition') AS int) AS EngineEdition,
       CAST(SERVERPROPERTY('Edition') AS nvarchar(128)) AS Edition,
       CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(32)) AS ProductVersion,
       d.recovery_model_desc AS RecoveryModel, d.state_desc AS State
FROM sys.databases d WHERE d.name = @db
"@ @{ db = $Database }
    if ($info.Rows.Count -eq 0) { throw "Database '$Database' does not exist on $ServerInstance." }
    $row = $info.Rows[0]
    if ($row.State -ne 'ONLINE') { throw "Database '$Database' is $($row.State), not ONLINE." }
    # Backup compression exists in Standard and Enterprise (EngineEdition 2 and 3); Express (4), Web and LocalDB refuse it.
    $compression = ($row.EngineEdition -in 2, 3) -and ($row.Edition -notmatch 'Express|Web')
    $recovery = [string]$row.RecoveryModel
    Write-Host "  $($row.Edition) $($row.ProductVersion); recovery model $recovery; compression $(if ($compression) { 'on' } else { 'not supported, omitted' })"
    $summary.server = $ServerInstance
    $summary.database = $Database
    $summary.edition = [string]$row.Edition
    $summary.recoveryModel = $recovery

    $stamp = Get-Date
    $stampText = $stamp.ToString('yyyyMMdd_HHmmss')

    if ($LogOnly) {
        if ($recovery -ne 'FULL') { throw "-LogOnly needs the FULL recovery model; '$Database' is $recovery." }
        $newest = @(Get-ChildItem -LiteralPath $BackupRoot -Directory | Where-Object { $_.Name -match $setPattern } | Sort-Object Name -Descending)
        if ($newest.Count -eq 0) { throw "No backup set for '$Database' under $BackupRoot yet; take a full backup first." }
        $setFolder = $newest[0].FullName
        Write-Host "  Log backup into existing set $($newest[0].Name)"
    }
    else {
        $setFolder = Join-Path $BackupRoot "${Database}_$stampText"
        New-Item -ItemType Directory -Path $setFolder | Out-Null

        # --- Full backup ----------------------------------------------------------------------------------------
        $bakPath = Join-Path $setFolder "$Database.bak"
        $options = @('CHECKSUM', 'INIT', 'FORMAT', 'STATS = 10', "NAME = N'$Database full'")
        if ($compression) { $options += 'COMPRESSION' }
        $t = [System.Diagnostics.Stopwatch]::StartNew()
        Invoke-Sql $conn "BACKUP DATABASE $dbIdent TO DISK = @path WITH $($options -join ', ')" @{ path = $bakPath } -TimeoutSeconds 0 | Out-Null
        $bakSize = (Get-Item -LiteralPath $bakPath).Length
        Write-Host ("  Full backup   {0,10}  {1}  {2}" -f (Format-Size $bakSize), $t.Elapsed.ToString('hh\:mm\:ss'), $bakPath)

        $t.Restart()
        Invoke-Sql $conn 'RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM' @{ path = $bakPath } -TimeoutSeconds 0 | Out-Null
        Write-Host ("  Verified      {0,10}  {1}" -f '', $t.Elapsed.ToString('hh\:mm\:ss'))
        $summary.backupFile = [System.IO.Path]::GetFileName($bakPath)
        $summary.backupBytes = $bakSize
        $summary.compressed = $compression
    }

    # --- Transaction log ----------------------------------------------------------------------------------------
    if ($WithLog -or $LogOnly) {
        if ($recovery -eq 'FULL') {
            $trnPath = Join-Path $setFolder "${Database}_log_$stampText.trn"
            $options = @('CHECKSUM', 'INIT', 'FORMAT', "NAME = N'$Database log'")
            if ($compression) { $options += 'COMPRESSION' }
            $t = [System.Diagnostics.Stopwatch]::StartNew()
            Invoke-Sql $conn "BACKUP LOG $dbIdent TO DISK = @path WITH $($options -join ', ')" @{ path = $trnPath } -TimeoutSeconds 0 | Out-Null
            Invoke-Sql $conn 'RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM' @{ path = $trnPath } -TimeoutSeconds 0 | Out-Null
            $trnSize = (Get-Item -LiteralPath $trnPath).Length
            Write-Host ("  Log backup    {0,10}  {1}  {2} (verified)" -f (Format-Size $trnSize), $t.Elapsed.ToString('hh\:mm\:ss'), $trnPath)
            $summary.logFile = [System.IO.Path]::GetFileName($trnPath)
            $summary.logBytes = $trnSize
        }
        else {
            Write-Warning "Recovery model is $recovery; a transaction-log backup is not possible and was skipped. Set the database to FULL for point-in-time recovery."
            $summary.logFile = $null
        }
    }

    # --- Attachments --------------------------------------------------------------------------------------------
    $attachmentSummaries = @()
    if (-not $LogOnly -and -not $SkipAttachments) {
        if (-not (Test-Path -LiteralPath $AttachmentsPath -PathType Container)) { throw "Attachments folder '$AttachmentsPath' does not exist." }
        $AttachmentsPath = (Resolve-Path -LiteralPath $AttachmentsPath).Path
        $sources = @(@{ Name = 'attachments'; Path = $AttachmentsPath })
        $privatePath = $AttachmentsPath.TrimEnd('\', '/') + '-private'
        if (Test-Path -LiteralPath $privatePath -PathType Container) { $sources += @{ Name = 'attachments-private'; Path = $privatePath } }
        else { Write-Host "  No private sibling folder next to the attachments folder; only the public folder is copied." }

        foreach ($s in $sources) {
            $t = [System.Diagnostics.Stopwatch]::StartNew()
            $result = Backup-Attachments -source $s.Path -setFolder $setFolder -name $s.Name -zip ([bool]$ZipAttachments) -tool $CopyTool
            Write-Host ("  {0,-19} {1,10}  {2}  {3} files -> {4}" -f $s.Name, (Format-Size $result.StoredBytes), $t.Elapsed.ToString('hh\:mm\:ss'), $result.Files, $result.Target)
            $attachmentSummaries += [ordered]@{ name = $result.Name; stored = [System.IO.Path]::GetFileName($result.Target); files = $result.Files; bytes = $result.SourceBytes }
        }
    }
    $summary.attachments = $attachmentSummaries

    # --- Manifest -----------------------------------------------------------------------------------------------
    if (-not $LogOnly) {
        $summary.takenAtUtc = $stamp.ToUniversalTime().ToString('o')
        $summary.durationSeconds = [math]::Round($clock.Elapsed.TotalSeconds, 1)
        $summary | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $setFolder 'manifest.json') -Encoding utf8
    }

    # --- Retention (full runs only, and only once everything above succeeded) -------------------------------------
    $deleted = 0
    if (-not $LogOnly -and $RetentionDays -gt 0) {
        $cutoff = $stamp.AddDays(-$RetentionDays)
        foreach ($dir in Get-ChildItem -LiteralPath $BackupRoot -Directory) {
            if (-not ($dir.Name -match $retentionPattern)) { continue }
            $taken = [datetime]::ParseExact($Matches[1], 'yyyyMMdd_HHmmss', [cultureinfo]::InvariantCulture)
            if ($taken -lt $cutoff) {
                Remove-Item -LiteralPath $dir.FullName -Recurse -Force
                $deleted++
                Write-Host "  Retention: removed $($dir.Name)"
            }
        }
    }

    $clock.Stop()
    $parts = @("OK", "set=$([System.IO.Path]::GetFileName($setFolder))")
    if ($LogOnly) { $parts += 'mode=log-only' }
    if ($summary.Contains('backupBytes')) { $parts += "bak=$(Format-Size $summary.backupBytes)" }
    if ($summary.Contains('logBytes')) { $parts += "trn=$(Format-Size $summary.logBytes)" }
    foreach ($a in $attachmentSummaries) { $parts += "$($a.name)=$($a.files) files $(Format-Size $a.bytes)" }
    if ($deleted) { $parts += "retention-deleted=$deleted" }
    $parts += "duration=$($clock.Elapsed.ToString('hh\:mm\:ss'))"
    Write-RunLog $BackupRoot ($parts -join ' ')
    Write-Host "Done in $($clock.Elapsed.ToString('hh\:mm\:ss')): $setFolder" -ForegroundColor Green
    exit 0
}
catch {
    $clock.Stop()
    $message = ($_.Exception.Message -replace '\s+', ' ').Trim()
    Write-Host "FAILED: $message" -ForegroundColor Red
    if ($setFolder -and -not $LogOnly -and (Test-Path -LiteralPath $setFolder)) {
        # A half-built set must never look complete to -LogOnly, to retention or to the restore script.
        $failedName = $setFolder + '.failed'
        try { Rename-Item -LiteralPath $setFolder -NewName ([System.IO.Path]::GetFileName($failedName)) -Force; Write-Host "Partial set kept as $failedName for inspection." } catch { }
    }
    if ($BackupRoot -and (Test-Path -LiteralPath $BackupRoot)) {
        $setName = if ($setFolder) { [System.IO.Path]::GetFileName($setFolder) } else { '-' }
        try { Write-RunLog $BackupRoot "FAIL set=$setName duration=$($clock.Elapsed.ToString('hh\:mm\:ss')) error=$message" } catch { }
    }
    exit 1
}
finally {
    if ($conn) { $conn.Dispose() }
}
