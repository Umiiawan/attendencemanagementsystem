# Retained tests for the installer SHA-256 helper and pre-upgrade manifest validation.
# Runs under Windows PowerShell 5.1 and PowerShell 7 on Windows, and under PowerShell 7 elsewhere.
[CmdletBinding()]
param()

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'InstallerIntegrity.ps1')

function Assert-Equal([string]$Expected, [string]$Actual, [string]$Name) {
    if ($Expected -ne $Actual) { throw "FAILED: $Name expected $Expected but got $Actual." }
    Write-Host "[PASS] $Name"
}

function Assert-Throws([scriptblock]$Action, [string]$Name) {
    try {
        & $Action | Out-Null
    } catch {
        Write-Host "[PASS] $Name"
        return
    }
    throw "FAILED: $Name did not fail."
}

$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('attendance-sha256-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $temp | Out-Null
try {
    $encoding = [System.Text.UTF8Encoding]::new($false)

    $abc = Join-Path $temp 'abc.txt'
    [System.IO.File]::WriteAllText($abc, 'abc', $encoding)
    Assert-Equal 'ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad' (Get-Sha256 -Path $abc) 'known vector abc'

    $empty = Join-Path $temp 'empty.bin'
    [System.IO.File]::WriteAllBytes($empty, [byte[]]@())
    Assert-Equal 'e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855' (Get-Sha256 -Path $empty) 'empty file'

    $large = Join-Path $temp 'large.bin'
    [System.IO.File]::WriteAllBytes($large, (New-Object byte[] (8 * 1024 * 1024)))
    Assert-Equal '2daeb1f36095b44b318410b3f4e8b5d989dcc7bb023d1426c492dab0a3053e74' (Get-Sha256 -Path $large) 'large file'

    $spacedDir = Join-Path $temp 'path with spaces'
    New-Item -ItemType Directory -Force -Path $spacedDir | Out-Null
    $unicodeName = 'unicode-' + [char]0x6D4B + [char]0x8BD5 + '.bin'
    $unicodeFile = Join-Path $spacedDir $unicodeName
    [System.IO.File]::WriteAllText($unicodeFile, 'abc', $encoding)
    Assert-Equal 'ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad' (Get-Sha256 -Path $unicodeFile) 'path with spaces and Unicode'

    Assert-Throws { Get-Sha256 -Path (Join-Path $temp 'missing.bin') } 'missing file'

    $locked = Join-Path $temp 'inaccessible.bin'
    [System.IO.File]::WriteAllText($locked, 'abc', $encoding)
    if ([System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT) {
        $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value
        & icacls.exe $locked /deny ('*' + $sid + ':(R)') | Out-Null
        try { Assert-Throws { Get-Sha256 -Path $locked } 'inaccessible file' }
        finally { & icacls.exe $locked /remove:d ('*' + $sid) | Out-Null }
    } else {
        & chmod 000 $locked
        try {
            if ((& id -u).Trim() -eq '0') {
                Write-Host '[SKIP] inaccessible file (running as root)'
            } else {
                Assert-Throws { Get-Sha256 -Path $locked } 'inaccessible file'
            }
        } finally { & chmod 600 $locked }
    }

    $dump = Join-Path $temp 'pre-upgrade-test.dump'
    [System.IO.File]::WriteAllText($dump, 'verified backup payload', $encoding)
    $manifest = [pscustomobject]@{
        dumpFile = [System.IO.Path]::GetFileName($dump)
        dumpBytes = (Get-Item -LiteralPath $dump).Length
        dumpSha256 = (Get-Sha256 -Path $dump)
    }
    Assert-PreUpgradeBackupIntegrity $dump $manifest
    Write-Host '[PASS] backup manifest checksum accuracy'

    $wrongSize = [pscustomobject]@{
        dumpFile = $manifest.dumpFile
        dumpBytes = ([long]$manifest.dumpBytes + 1)
        dumpSha256 = $manifest.dumpSha256
    }
    Assert-Throws { Assert-PreUpgradeBackupIntegrity $dump $wrongSize } 'backup size mismatch rejected'

    $stream = [System.IO.File]::Open($dump, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite)
    try {
        $original = [int]$stream.ReadByte()
        $stream.Position = 0
        $stream.WriteByte([byte]($original -bxor 0xFF))
    } finally { $stream.Dispose() }
    Assert-Throws { Assert-PreUpgradeBackupIntegrity $dump $manifest } 'corrupted backup rejected'

    Write-Host 'PASS: installer integrity tests completed.'
} finally {
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
exit 0
