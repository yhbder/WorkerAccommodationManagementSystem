<#
.SYNOPSIS
  Restores a backup set made by Backup-Accommodation.ps1: the database (full backup plus optional log backups)
  to a database name of your choice, and the attachments copy to a folder of your choice.

.DESCRIPTION
  Two ways to name the source:
    -BackupSet <folder>    a set folder written by Backup-Accommodation.ps1; the .bak, every .trn (in name order)
                           and the attachments / attachments-private items are discovered in it.
    -BackupFile <.bak>     an explicit full backup; add -LogBackups <.trn, ...> and -AttachmentsSource yourself.

  The database restore:
    1. RESTORE VERIFYONLY WITH CHECKSUM, then RESTORE HEADERONLY / FILELISTONLY to learn what the file holds.
    2. MOVE every data and log file to -DataPath (default: the target instance's default data and log paths,
       or the existing files of the target database when -Replace overwrites one), named after the target
       database so a side-by-side copy never collides with the live database's files.
    3. RESTORE DATABASE ... WITH CHECKSUM (NORECOVERY while log backups follow), RESTORE LOG for each .trn in
       order, RESTORE ... WITH RECOVERY, MULTI_USER. WITH REPLACE is used only when -Replace is given; without
       it an existing target database is a hard error.
    4. Optional DBCC CHECKDB (-CheckDb) for the quarterly restore test.

  The attachments restore copies the public folder (or expands the zip) to -AttachmentsTarget and the private
  sibling to "<AttachmentsTarget>-private". A non-empty target is refused unless -Replace is given; with
  -Replace, files from the backup overwrite files of the same name and files that are not in the backup are
  left where they are (nothing is deleted).

  The plan is printed before anything happens. The script asks nothing: -WhatIf prints the plan and stops,
  -Replace is the only consent to overwrite, and there is no interactive prompt.

  Permissions (Windows authentication only): CREATE DATABASE on the instance (dbcreator), or sysadmin when
  -Replace must drop connections to an existing database; read access to the backup set; write access to
  -DataPath for the SQL Server service account; write access to -AttachmentsTarget for the account running the script.

.PARAMETER ServerInstance
  Target SQL Server instance. Default: $env:ACCOMMODATION_SQL_SERVER.

.PARAMETER BackupSet
  Set folder (<BackupRoot>\<Database>_yyyyMMdd_HHmmss). Either this or -BackupFile.

.PARAMETER BackupFile
  Full backup (.bak). Either this or -BackupSet.

.PARAMETER LogBackups
  Transaction-log backups (.trn) to apply after the full backup, oldest first. Discovered from -BackupSet when omitted.
  Pass -NoLogs to restore the full backup alone even when the set holds log backups.

.PARAMETER TargetDatabase
  Name of the database to create (or to overwrite with -Replace).

.PARAMETER DataPath
  Folder for the restored .mdf/.ndf/.ldf files as seen by the SQL Server service. Default: the instance's default
  data and log paths (SERVERPROPERTY InstanceDefaultDataPath / InstanceDefaultLogPath).

.PARAMETER AttachmentsSource
  attachments folder or attachments.zip from a set. Discovered from -BackupSet when omitted. The private sibling
  (attachments-private / attachments-private.zip) next to it is restored too when present.

.PARAMETER AttachmentsTarget
  Folder that becomes the API's Attachments:RootPath. Omit it to restore the database only.

.PARAMETER Replace
  Allow overwriting: RESTORE ... WITH REPLACE over an existing target database (its connections are dropped),
  and copying into a non-empty attachments target.

.PARAMETER CheckDb
  Run DBCC CHECKDB WITH NO_INFOMSGS on the restored database and fail if it reports anything.

.PARAMETER NoLogs
  Ignore the .trn files in the set.

.EXAMPLE
  # side-by-side check on the test instance
  ./deploy/Restore-Accommodation.ps1 -ServerInstance 'SQLTEST' -BackupSet 'D:\Backups\Accommodation\CpcAccommodation_20261208_020000' `
      -TargetDatabase CpcAccommodation_RestoreCheck -AttachmentsTarget 'D:\RestoreCheck\attachments' -CheckDb

.EXAMPLE
  # incident: put production back as it was, API stopped first
  ./deploy/Restore-Accommodation.ps1 -ServerInstance 'SQLHOST\ACCOMMODATION' -BackupSet '\\backup\accommodation\CpcAccommodation_20261208_020000' `
      -TargetDatabase CpcAccommodation -AttachmentsTarget 'D:\CpcAccommodation\attachments' -Replace

.NOTES
  Exit codes: 0 success, 1 any failure. A line is appended to restore.log next to the set folders (when writable).
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$ServerInstance = $env:ACCOMMODATION_SQL_SERVER,
    [string]$BackupSet,
    [string]$BackupFile,
    [string[]]$LogBackups,
    [string]$TargetDatabase,
    [string]$DataPath,
    [string]$AttachmentsSource,
    [string]$AttachmentsTarget,
    [switch]$Replace,
    [switch]$CheckDb,
    [switch]$NoLogs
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

function Quote-Literal([string]$text) { return "N'" + $text.Replace("'", "''") + "'" }

function Open-Sql([string]$instance) {
    $builder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
    $builder['Data Source'] = $instance
    $builder['Initial Catalog'] = 'master'
    $builder['Integrated Security'] = $true
    $builder['TrustServerCertificate'] = $true
    $builder['Connect Timeout'] = 30
    $builder['Application Name'] = 'Accommodation restore'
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
        [int]$TimeoutSeconds = 60
    )
    $cmd = $Connection.CreateCommand()
    $cmd.CommandText = $Sql
    $cmd.CommandTimeout = $TimeoutSeconds
    foreach ($k in $Parameters.Keys) { [void]$cmd.Parameters.AddWithValue($k, $Parameters[$k]) }
    try {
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

function Restore-Attachments([string]$source, [string]$target, [bool]$replace) {
    if (Test-Path -LiteralPath $target) {
        $existing = Get-FolderStats $target
        if ($existing.Files -gt 0 -and -not $replace) {
            throw "Attachments target '$target' already holds $($existing.Files) files; pass -Replace to copy over them or choose an empty folder."
        }
    }
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    $expected = 0
    if ($source -like '*.zip') {
        $archive = [System.IO.Compression.ZipFile]::OpenRead($source)
        try { $expected = @($archive.Entries | Where-Object { -not $_.FullName.EndsWith('/') }).Count } finally { $archive.Dispose() }
        if ($expected -gt 0) { Expand-Archive -LiteralPath $source -DestinationPath $target -Force }
    }
    else {
        $expected = (Get-FolderStats $source).Files
        if ($expected -gt 0) {
            if (Get-Command robocopy.exe -ErrorAction SilentlyContinue) {
                $output = & robocopy.exe $source $target /E /R:2 /W:5 /NFL /NDL /NJH /NJS /NP /NC /NS
                if ($LASTEXITCODE -ge 8) { throw "robocopy failed with exit code $LASTEXITCODE copying '$source': $($output -join ' ')" }
                $global:LASTEXITCODE = 0
            }
            else {
                Copy-Item -Path (Join-Path $source '*') -Destination $target -Recurse -Force
            }
        }
    }
    $after = Get-FolderStats $target
    if ($after.Files -lt $expected) { throw "Attachments target '$target' holds $($after.Files) files after the copy, the backup has $expected." }
    return [pscustomobject]@{ Restored = $expected; Present = $after.Files; Bytes = $after.Bytes }
}

function Write-RunLog([string]$path, [string]$line) {
    try {
        $stamp = (Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz')
        Add-Content -LiteralPath $path -Value "$stamp $line" -Encoding utf8
    }
    catch { Write-Verbose "Could not append to $path : $($_.Exception.Message)" }
}

# ---------------------------------------------------------------------------------------------------------------
# Resolve the source
# ---------------------------------------------------------------------------------------------------------------

$clock = [System.Diagnostics.Stopwatch]::StartNew()
$conn = $null
$logPath = $null

try {
    if (-not $ServerInstance) { throw 'ServerInstance is required (parameter or ACCOMMODATION_SQL_SERVER).' }
    if (-not $BackupSet -and -not $BackupFile) { throw 'Give -BackupSet <folder> or -BackupFile <.bak>.' }
    if (-not $TargetDatabase) { throw 'TargetDatabase is required.' }   # a plain check, not a Mandatory prompt: the script never asks
    $targetIdent = Quote-Identifier $TargetDatabase

    if ($BackupSet) {
        if (-not (Test-Path -LiteralPath $BackupSet -PathType Container)) { throw "Backup set folder '$BackupSet' does not exist." }
        $BackupSet = (Resolve-Path -LiteralPath $BackupSet).Path
        if (-not $BackupFile) {
            $baks = @(Get-ChildItem -LiteralPath $BackupSet -File -Filter '*.bak')
            if ($baks.Count -ne 1) { throw "Expected exactly one .bak in '$BackupSet', found $($baks.Count)." }
            $BackupFile = $baks[0].FullName
        }
        if (-not $LogBackups -and -not $NoLogs) {
            $LogBackups = @(Get-ChildItem -LiteralPath $BackupSet -File -Filter '*.trn' | Sort-Object Name | ForEach-Object FullName)
        }
        if (-not $AttachmentsSource) {
            foreach ($candidate in 'attachments', 'attachments.zip') {
                $p = Join-Path $BackupSet $candidate
                if (Test-Path -LiteralPath $p) { $AttachmentsSource = $p; break }
            }
        }
    }
    if ($NoLogs) { $LogBackups = @() }
    if (-not $LogBackups) { $LogBackups = @() }
    if (-not (Test-Path -LiteralPath $BackupFile -PathType Leaf)) { throw "Backup file '$BackupFile' does not exist." }
    $BackupFile = (Resolve-Path -LiteralPath $BackupFile).Path
    foreach ($l in $LogBackups) { if (-not (Test-Path -LiteralPath $l -PathType Leaf)) { throw "Log backup '$l' does not exist." } }
    $logPath = Join-Path (Split-Path (Split-Path $BackupFile -Parent) -Parent) 'restore.log'

    $privateSource = $null
    if ($AttachmentsTarget) {
        if (-not $AttachmentsSource) { throw 'AttachmentsTarget was given but no attachments item was found or named (-AttachmentsSource).' }
        if (-not (Test-Path -LiteralPath $AttachmentsSource)) { throw "Attachments source '$AttachmentsSource' does not exist." }
        $AttachmentsSource = (Resolve-Path -LiteralPath $AttachmentsSource).Path
        $dir = Split-Path $AttachmentsSource -Parent
        $leaf = Split-Path $AttachmentsSource -Leaf
        $privateLeaf = if ($leaf -like '*.zip') { $leaf.Substring(0, $leaf.Length - 4) + '-private.zip' } else { "$leaf-private" }
        $p = Join-Path $dir $privateLeaf
        if (Test-Path -LiteralPath $p) { $privateSource = $p }
        # Refuse a non-empty target before the database is touched, so a refused run changes nothing at all.
        $targets = @($AttachmentsTarget)
        if ($privateSource) { $targets += $AttachmentsTarget.TrimEnd('\', '/') + '-private' }
        foreach ($t in $targets) {
            if ((Test-Path -LiteralPath $t) -and (Get-FolderStats $t).Files -gt 0 -and -not $Replace) {
                throw "Attachments target '$t' already holds files; pass -Replace to copy over them or choose an empty folder."
            }
        }
    }
    elseif ($AttachmentsSource) {
        Write-Warning 'An attachments source is present but -AttachmentsTarget was not given; only the database is restored.'
    }

    # -----------------------------------------------------------------------------------------------------------
    # Inspect the backup and the target
    # -----------------------------------------------------------------------------------------------------------
    $conn = Open-Sql $ServerInstance
    Invoke-Sql $conn 'RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM' @{ path = $BackupFile } -TimeoutSeconds 0 | Out-Null
    $header = (Invoke-Sql $conn 'RESTORE HEADERONLY FROM DISK = @path' @{ path = $BackupFile } -TimeoutSeconds 0).Rows[0]
    if ([int]$header.BackupType -ne 1) { throw "'$BackupFile' is not a full database backup (BackupType $($header.BackupType))." }
    $files = Invoke-Sql $conn 'RESTORE FILELISTONLY FROM DISK = @path' @{ path = $BackupFile } -TimeoutSeconds 0

    $instance = (Invoke-Sql $conn @"
SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(260)) AS DataPath,
       CAST(SERVERPROPERTY('InstanceDefaultLogPath') AS nvarchar(260)) AS LogPath,
       CAST(SERVERPROPERTY('Edition') AS nvarchar(128)) AS Edition,
       CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(32)) AS ProductVersion
"@).Rows[0]
    $existing = Invoke-Sql $conn 'SELECT state_desc FROM sys.databases WHERE name = @n' @{ n = $TargetDatabase }
    $targetExists = $existing.Rows.Count -gt 0
    if ($targetExists -and -not $Replace) {
        throw "Database '$TargetDatabase' already exists on $ServerInstance. Choose another name, or pass -Replace to overwrite it."
    }
    $existingFiles = @{}
    if ($targetExists) {
        $t = Invoke-Sql $conn 'SELECT name, physical_name, type FROM sys.master_files WHERE database_id = DB_ID(@n)' @{ n = $TargetDatabase }
        foreach ($r in $t.Rows) { $existingFiles[[string]$r.name] = [string]$r.physical_name }
    }

    $dataDir = if ($DataPath) { $DataPath } else { [string]$instance.DataPath }
    $logDir = if ($DataPath) { $DataPath } else { [string]$instance.LogPath }
    if (-not $dataDir -or -not $logDir) { throw 'The instance reports no default data/log path; pass -DataPath.' }
    $safeName = ($TargetDatabase -replace '[\\/:*?"<>|]', '_')

    $moves = @()
    $dataIndex = 0
    $logIndex = 0
    foreach ($f in $files.Rows) {
        $logical = [string]$f.LogicalName
        $ext = [System.IO.Path]::GetExtension([string]$f.PhysicalName)
        $type = [string]$f.Type
        if ($existingFiles.ContainsKey($logical)) {
            $physical = $existingFiles[$logical]              # overwrite the target's own file (incident restore)
        }
        elseif ($type -eq 'L') {
            $logIndex++
            $suffix = if ($logIndex -eq 1) { '_log' } else { "_log$logIndex" }
            if (-not $ext) { $ext = '.ldf' }
            $physical = Join-Path $logDir "$safeName$suffix$ext"
        }
        else {
            $dataIndex++
            if ($type -eq 'S') { $physical = Join-Path $dataDir "${safeName}_$logical" }   # FILESTREAM container
            else {
                if (-not $ext) { $ext = if ($dataIndex -eq 1) { '.mdf' } else { '.ndf' } }
                $suffix = if ($dataIndex -eq 1) { '' } else { "_$dataIndex" }
                $physical = Join-Path $dataDir "$safeName$suffix$ext"
            }
        }
        $moves += [pscustomobject]@{ Logical = $logical; Type = $type; Physical = $physical; Original = [string]$f.PhysicalName }
    }

    # -----------------------------------------------------------------------------------------------------------
    # Plan
    # -----------------------------------------------------------------------------------------------------------
    $bakSize = (Get-Item -LiteralPath $BackupFile).Length
    Write-Host 'Restore plan' -ForegroundColor Cyan
    Write-Host "  Instance            $ServerInstance ($($instance.Edition) $($instance.ProductVersion))"
    Write-Host "  Backup file         $BackupFile ($(Format-Size $bakSize))"
    Write-Host "  Taken from          [$($header.DatabaseName)] on $($header.ServerName), finished $($header.BackupFinishDate), recovery model $($header.RecoveryModel)"
    Write-Host "  Log backups         $(if ($LogBackups.Count) { "$($LogBackups.Count): " + (($LogBackups | ForEach-Object { Split-Path $_ -Leaf }) -join ', ') } else { 'none' })"
    Write-Host "  Target database     [$TargetDatabase] $(if ($targetExists) { 'EXISTS and will be overwritten (WITH REPLACE)' } else { 'new' })"
    foreach ($m in $moves) { Write-Host ("  MOVE {0,-28} -> {1}" -f "'$($m.Logical)' ($($m.Type))", $m.Physical) }
    Write-Host "  CHECKDB             $(if ($CheckDb) { 'yes' } else { 'no' })"
    if ($AttachmentsTarget) {
        Write-Host "  Attachments         $AttachmentsSource -> $AttachmentsTarget"
        if ($privateSource) { Write-Host "  Private documents   $privateSource -> $AttachmentsTarget-private" }
        else { Write-Host '  Private documents   none in the set' }
    }
    else { Write-Host '  Attachments         not restored (no -AttachmentsTarget)' }

    if (-not $PSCmdlet.ShouldProcess("[$TargetDatabase] on $ServerInstance", 'Restore')) {
        Write-Host 'Nothing done (-WhatIf).' -ForegroundColor Yellow
        exit 0
    }

    # -----------------------------------------------------------------------------------------------------------
    # Database
    # -----------------------------------------------------------------------------------------------------------
    $t = [System.Diagnostics.Stopwatch]::StartNew()
    if ($targetExists) {
        Write-Host "  Disconnecting users from [$TargetDatabase]..."
        Invoke-Sql $conn "ALTER DATABASE $targetIdent SET SINGLE_USER WITH ROLLBACK IMMEDIATE" -TimeoutSeconds 0 | Out-Null
    }
    $moveClauses = ($moves | ForEach-Object { "MOVE $(Quote-Literal $_.Logical) TO $(Quote-Literal $_.Physical)" }) -join ",`n    "
    $options = @('CHECKSUM', 'STATS = 10')
    if ($Replace -and $targetExists) { $options += 'REPLACE' }
    $options += $(if ($LogBackups.Count) { 'NORECOVERY' } else { 'RECOVERY' })
    $sql = "RESTORE DATABASE $targetIdent FROM DISK = @path WITH`n    $moveClauses,`n    $($options -join ', ')"
    Invoke-Sql $conn $sql @{ path = $BackupFile } -TimeoutSeconds 0 | Out-Null
    Write-Host ("  Database restored     {0}" -f $t.Elapsed.ToString('hh\:mm\:ss'))

    $n = 0
    foreach ($trn in $LogBackups) {
        $n++
        $t.Restart()
        Invoke-Sql $conn 'RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM' @{ path = $trn } -TimeoutSeconds 0 | Out-Null
        Invoke-Sql $conn "RESTORE LOG $targetIdent FROM DISK = @path WITH CHECKSUM, NORECOVERY" @{ path = $trn } -TimeoutSeconds 0 | Out-Null
        Write-Host ("  Log {0}/{1} applied       {2}  {3}" -f $n, $LogBackups.Count, $t.Elapsed.ToString('hh\:mm\:ss'), (Split-Path $trn -Leaf))
    }
    if ($LogBackups.Count) { Invoke-Sql $conn "RESTORE DATABASE $targetIdent WITH RECOVERY" -TimeoutSeconds 0 | Out-Null }
    Invoke-Sql $conn "ALTER DATABASE $targetIdent SET MULTI_USER" -TimeoutSeconds 0 | Out-Null

    $state = (Invoke-Sql $conn 'SELECT state_desc FROM sys.databases WHERE name = @n' @{ n = $TargetDatabase }).Rows[0].state_desc
    if ($state -ne 'ONLINE') { throw "Database '$TargetDatabase' is $state after the restore." }

    if ($CheckDb) {
        $t.Restart()
        $cmd = $conn.CreateCommand()
        $cmd.CommandText = "DBCC CHECKDB ($targetIdent) WITH NO_INFOMSGS, TABLERESULTS"
        $cmd.CommandTimeout = 0
        $problems = New-Object System.Data.DataTable
        try { [void](New-Object System.Data.SqlClient.SqlDataAdapter $cmd).Fill($problems) } finally { $cmd.Dispose() }
        if ($problems.Rows.Count -gt 0) {
            $problems | Format-Table -AutoSize | Out-String | Write-Host
            throw "DBCC CHECKDB reported $($problems.Rows.Count) row(s) for '$TargetDatabase'."
        }
        Write-Host ("  CHECKDB clean         {0}" -f $t.Elapsed.ToString('hh\:mm\:ss'))
    }

    # -----------------------------------------------------------------------------------------------------------
    # Attachments
    # -----------------------------------------------------------------------------------------------------------
    $attachmentNote = 'attachments=skipped'
    if ($AttachmentsTarget) {
        $t.Restart()
        $r = Restore-Attachments -source $AttachmentsSource -target $AttachmentsTarget -replace ([bool]$Replace)
        Write-Host ("  Attachments restored  {0}  {1} files ({2}) -> {3}" -f $t.Elapsed.ToString('hh\:mm\:ss'), $r.Restored, (Format-Size $r.Bytes), $AttachmentsTarget)
        $attachmentNote = "attachments=$($r.Restored) files"
        if ($privateSource) {
            $t.Restart()
            $pt = $AttachmentsTarget.TrimEnd('\', '/') + '-private'
            $r2 = Restore-Attachments -source $privateSource -target $pt -replace ([bool]$Replace)
            Write-Host ("  Private restored      {0}  {1} files ({2}) -> {3}" -f $t.Elapsed.ToString('hh\:mm\:ss'), $r2.Restored, (Format-Size $r2.Bytes), $pt)
            $attachmentNote += " private=$($r2.Restored) files"
        }
    }

    $clock.Stop()
    Write-RunLog $logPath "OK target=$TargetDatabase source=$(Split-Path $BackupFile -Leaf) logs=$($LogBackups.Count) replace=$([bool]($Replace -and $targetExists)) checkdb=$([bool]$CheckDb) $attachmentNote duration=$($clock.Elapsed.ToString('hh\:mm\:ss'))"
    Write-Host "Done in $($clock.Elapsed.ToString('hh\:mm\:ss')): [$TargetDatabase] is online on $ServerInstance." -ForegroundColor Green
    exit 0
}
catch {
    $clock.Stop()
    $message = ($_.Exception.Message -replace '\s+', ' ').Trim()
    Write-Host "FAILED: $message" -ForegroundColor Red
    if ($logPath) { Write-RunLog $logPath "FAIL target=$TargetDatabase duration=$($clock.Elapsed.ToString('hh\:mm\:ss')) error=$message" }
    exit 1
}
finally {
    if ($conn) { $conn.Dispose() }
}
