[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$BackupDirectory,
    [ValidatePattern('^(?:[01][0-9]|2[0-3]):[0-5][0-9]$')][string]$At = '02:00'
)

$ErrorActionPreference = 'Stop'
$taskName = 'Hospital Management System Daily Backup'
if (-not (Test-Path -LiteralPath $BackupDirectory -PathType Container)) {
    throw 'Select an existing protected directory for hospital backups.'
}

$folder = (Resolve-Path -LiteralPath $BackupDirectory).ProviderPath
$script = Join-Path $PSScriptRoot 'Backup-HospitalDatabase.ps1'
$arguments = '-NoProfile -NonInteractive -File "{0}" -BackupDirectory "{1}"' -f $script, ($folder -replace '\\+$', '$0$0')
$time = [DateTime]::ParseExact($At, 'HH:mm', [Globalization.CultureInfo]::InvariantCulture)
if (-not $PSCmdlet.ShouldProcess($taskName, "Schedule daily at $At using $folder")) { return }

if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    throw 'The backup task already exists. Open Task Scheduler to review or change it.'
}

$account = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
$action = New-ScheduledTaskAction -Execute (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe') -Argument $arguments
$trigger = New-ScheduledTaskTrigger -Daily -At $time
$principal = New-ScheduledTaskPrincipal -UserId $account -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Hours 2)
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings | Out-Null
Write-Output "Backup task registered at $At local time. It runs under $account while signed in."


