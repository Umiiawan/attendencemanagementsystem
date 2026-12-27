# Focused synthetic check; never connects to any database or uses an installed recovery key.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$SetupExe)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
. (Join-Path $PSScriptRoot 'InstallerIntegrity.ps1')
$SetupExe = (Resolve-Path -LiteralPath $SetupExe).Path
$root = Join-Path ([IO.Path]::GetTempPath()) ('aaa-h13-' + [Guid]::NewGuid().ToString('N'))
$previousKeyPath = $env:Backup__EncryptionKeyPath
function Invoke-Check([bool]$ExpectedSuccess, [string[]]$Command) {
    & $SetupExe @Command
    if (($LASTEXITCODE -eq 0) -ne $ExpectedSuccess) { throw ('Unexpected result: ' + $Command[0]) }
}
try {
    New-Item -ItemType Directory -Path $root | Out-Null
    Protect-Path $root $true
    foreach ($dir in @('keys','archives')) {
        New-Item -ItemType Directory -Path (Join-Path $root $dir) | Out-Null
        Protect-Path (Join-Path $root $dir) $true
    }
    $env:Backup__EncryptionKeyPath = Join-Path $root 'keys\recovery.key'
    $plain = Join-Path $root 'archives\synthetic.dump'
    $archive = $plain + '.enc'
    [IO.File]::WriteAllBytes($plain, [Text.Encoding]::UTF8.GetBytes('Synthetic H13 fixture; not a database dump.'))
    Protect-Path $plain $false
    Invoke-Check $true @('backup-key','create','--confirm-new-key')
    Invoke-Check $true @('backup-key','check')
    Invoke-Check $false @('backup-key','create','--confirm-new-key')
    Invoke-Check $true @('protect-upgrade-backup',$plain,$archive)
    Invoke-Check $true @('verify-upgrade-backup',$archive)
    $hash = Get-Sha256 $archive
    Invoke-Check $false @('protect-upgrade-backup',$plain,$archive)
    if ((Get-Sha256 $archive) -ne $hash) { throw 'Existing archive changed.' }
    $tampered = Join-Path $root 'archives\tampered.dump.enc'
    $bytes = [IO.File]::ReadAllBytes($archive)
    $bytes[$bytes.Length-1] = $bytes[$bytes.Length-1] -bxor 1
    [IO.File]::WriteAllBytes($tampered,$bytes)
    Protect-Path $tampered $false
    Invoke-Check $false @('verify-upgrade-backup',$tampered)
    $env:Backup__EncryptionKeyPath = Join-Path $root 'keys\missing.key'
    Invoke-Check $false @('verify-upgrade-backup',$archive)
    if (Test-Path -LiteralPath $env:Backup__EncryptionKeyPath) { throw 'Missing key was replaced.' }
    Write-Host 'PASS: H13 synthetic archive encryption, authentication, non-overwrite, tampering and missing-key checks.'
} finally {
    $env:Backup__EncryptionKeyPath = $previousKeyPath
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}

# All assertions and cleanup completed successfully.
exit 0
