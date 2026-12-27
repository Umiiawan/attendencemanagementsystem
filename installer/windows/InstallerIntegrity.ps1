# SHA-256 and pre-upgrade manifest verification shared by the installer helper and its retained tests.
# Uses only .NET so it works under Windows PowerShell 5.1 and PowerShell 7 without module autoloading.

function Get-Sha256 {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)][string]$Path)

    $stream = $null
    $sha = $null
    try {
        try {
            $stream = [System.IO.File]::OpenRead($Path)
        } catch {
            if ($_.Exception -is [System.IO.FileNotFoundException] -or $_.Exception -is [System.IO.DirectoryNotFoundException]) {
                throw "SHA-256 file is missing: $Path"
            }
            throw "SHA-256 file is unreadable or inaccessible: $Path. $($_.Exception.Message)"
        }
        $sha = [System.Security.Cryptography.SHA256]::Create()
        $bytes = $sha.ComputeHash($stream)
        $hash = [System.BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant()
        if ($hash -notmatch '^[0-9a-f]{64}$') { throw "SHA-256 produced an invalid digest for $Path." }
        return $hash
    } finally {
        if ($null -ne $stream) { $stream.Dispose() }
        if ($null -ne $sha) { $sha.Dispose() }
    }
}

function Assert-PreUpgradeBackupIntegrity {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$DumpPath,
        [Parameter(Mandatory = $true)]$Manifest
    )

    $expected = [string]$Manifest.dumpSha256
    if ($expected -notmatch '^[0-9a-f]{64}$') { throw 'The pre-upgrade manifest SHA-256 is missing or invalid.' }
    if ([string]$Manifest.dumpFile -ne [System.IO.Path]::GetFileName($DumpPath)) {
        throw 'The pre-upgrade manifest does not describe the selected dump file.'
    }
    if ($null -eq $Manifest.dumpBytes) { throw 'The pre-upgrade manifest byte count is missing.' }
    if (-not (Test-Path -LiteralPath $DumpPath -PathType Leaf)) { throw "The pre-upgrade dump is missing: $DumpPath" }
    if ((Get-Item -LiteralPath $DumpPath).Length -ne [long]$Manifest.dumpBytes) {
        throw 'The pre-upgrade dump size does not match its manifest.'
    }
    if ((Get-Sha256 -Path $DumpPath) -ne $expected) {
        throw 'The pre-upgrade dump SHA-256 does not match its manifest.'
    }
}

# Exact protected ACL, rather than grant-only edits that retain explicit foreign ACEs.
function Protect-Path([string]$Path, [bool]$IsDirectory) {
    if (-not (Test-Path -LiteralPath $Path)) { return }
    $item = Get-Item -LiteralPath $Path -Force
    if ($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) { throw "Protected path is a reparse point: $Path" }
    $acl = Get-Acl -LiteralPath $Path
    $acl.SetOwner([System.Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($rule in @($acl.Access)) { $acl.RemoveAccessRuleSpecific($rule) }
    $inherit = if ($IsDirectory) { [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit' } else { [System.Security.AccessControl.InheritanceFlags]::None }
    foreach ($sid in @('S-1-5-18', 'S-1-5-32-544')) {
        $identity = [System.Security.Principal.SecurityIdentifier]::new($sid)
        $rule = [System.Security.AccessControl.FileSystemAccessRule]::new($identity, 'FullControl', $inherit, 'None', 'Allow')
        $acl.AddAccessRule($rule)
    }
    Set-Acl -LiteralPath $Path -AclObject $acl -ErrorAction Stop
}
