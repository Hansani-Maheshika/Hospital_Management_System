[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BackupDirectory,
    [string]$PostgresBin = 'C:\Program Files\PostgreSQL\18\bin',
    [int]$Port = 5432,
    [string]$Database = 'hospital_management_dev',
    [string]$DatabaseUser = 'hospital_management_app'
)

$ErrorActionPreference = 'Stop'
$pgDump = Join-Path $PostgresBin 'pg_dump.exe'
$pgRestore = Join-Path $PostgresBin 'pg_restore.exe'
$psql = Join-Path $PostgresBin 'psql.exe'
$target = @('-h', '127.0.0.1', '-p', $Port.ToString(), '-U', $DatabaseUser)
$observed = & $psql -X --no-password -v ON_ERROR_STOP=1 @target -d $Database -At -c "SELECT current_database() || '|' || current_user"
if ($LASTEXITCODE -ne 0 -or $observed -ne "$Database|$DatabaseUser") {
    throw 'Could not verify the PostgreSQL backup target.'
}

$zone = [TimeZoneInfo]::FindSystemTimeZoneById('Sri Lanka Standard Time')
$hospitalNow = [TimeZoneInfo]::ConvertTimeFromUtc([DateTime]::UtcNow, $zone)
$day = $hospitalNow.ToString('yyyy-MM-dd')
$dailyDirectory = Join-Path $BackupDirectory 'daily'
$weeklyDirectory = Join-Path $BackupDirectory 'weekly'
New-Item -ItemType Directory -Force -Path $dailyDirectory | Out-Null
$output = Join-Path $dailyDirectory "hms-$day.dump"
$temp = "$output.$([Guid]::NewGuid().ToString('N')).tmp"
try {
    if (-not (Test-Path -LiteralPath $output -PathType Leaf)) {
        & $pgDump --no-password @target -d $Database --format=custom --file=$temp
        if ($LASTEXITCODE -ne 0) { throw 'Backup failed.' }
        & $pgRestore --list $temp | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'The backup could not be read.' }
        Move-Item -LiteralPath $temp -Destination $output
    }
    & $pgRestore --list $output | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'The existing daily archive could not be read.' }
    $offsetFromMonday = ([int]$hospitalNow.DayOfWeek + 6) % 7
    $week = $hospitalNow.AddDays(-$offsetFromMonday).ToString('yyyy-MM-dd')
    New-Item -ItemType Directory -Force -Path $weeklyDirectory | Out-Null
    $weekly = Join-Path $weeklyDirectory "hms-weekly-$week.dump"
    if (-not (Test-Path -LiteralPath $weekly -PathType Leaf)) {
        Copy-Item -LiteralPath $output -Destination $temp
        Move-Item -LiteralPath $temp -Destination $weekly
    }
    Write-Output "Verified daily archive ready for $day."
}
finally {
    if (Test-Path -LiteralPath $temp -PathType Leaf) { Remove-Item -LiteralPath $temp }
}


