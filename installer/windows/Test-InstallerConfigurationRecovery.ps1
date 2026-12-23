# Cross-platform tests for the pure configuration-recovery validator in the installer helper.
# These tests do not claim Windows Service Control Manager or NTFS behavior.
[CmdletBinding()]
param()

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$installerPath = Join-Path $PSScriptRoot 'Install-AttendanceSystem.ps1'
$source = Get-Content -LiteralPath $installerPath -Raw
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseInput($source, [ref]$tokens, [ref]$errors)
if ($errors.Count -gt 0) { throw ("Installer parse errors: " + ($errors | Out-String)) }
$node = $ast.Find({
    param($candidate)
    $candidate -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
    $candidate.Name -eq 'Test-AttendanceRecoverableConfiguration'
}, $true)
if ($null -eq $node) { throw 'Test-AttendanceRecoverableConfiguration was not found in the installer helper.' }
. ([scriptblock]::Create($node.Extent.Text))

function Assert-Result([bool]$Expected, $Configuration, [string]$Name) {
    if ((Test-AttendanceRecoverableConfiguration $Configuration) -ne $Expected) {
        throw "FAILED: $Name expected $Expected."
    }
    Write-Host "[PASS] $Name"
}

$testPassword = [Guid]::NewGuid().ToString('N')
$connectionString = 'Host=127.0.0.1;Port=5432;Database=attendance;Username=attendance_app;Password=' + $testPassword
$jwtKey = ([Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N'))
$valid = [pscustomobject]@{
    ConnectionStrings = [pscustomobject]@{ Default = $connectionString }
    Jwt = [pscustomobject]@{ Key = $jwtKey }
}
Assert-Result $true $valid 'valid configuration accepted'

$template = [pscustomobject]@{
    ConnectionStrings = [pscustomobject]@{ Default = '' }
    Jwt = [pscustomobject]@{ Key = '' }
}
Assert-Result $false $template 'packaged blank template rejected'
Assert-Result $false $null 'null configuration rejected'

$missingJwt = [pscustomobject]@{
    ConnectionStrings = [pscustomobject]@{ Default = $connectionString }
    Jwt = [pscustomobject]@{ Key = '' }
}
Assert-Result $false $missingJwt 'missing JWT key rejected'

$shortJwt = [pscustomobject]@{
    ConnectionStrings = [pscustomobject]@{ Default = $connectionString }
    Jwt = [pscustomobject]@{ Key = ('a' * 31) }
}
Assert-Result $false $shortJwt 'short JWT key rejected'

$missingPassword = [pscustomobject]@{
    ConnectionStrings = [pscustomobject]@{ Default = 'Host=127.0.0.1;Port=5432;Database=attendance;Username=attendance_app' }
    Jwt = [pscustomobject]@{ Key = $jwtKey }
}
Assert-Result $false $missingPassword 'connection string without password rejected'

$missingPort = [pscustomobject]@{
    ConnectionStrings = [pscustomobject]@{ Default = 'Host=127.0.0.1;Database=attendance;Username=attendance_app;Password=' + $testPassword }
    Jwt = [pscustomobject]@{ Key = $jwtKey }
}
Assert-Result $false $missingPort 'connection string without port rejected'

$malformed = [pscustomobject]@{
    ConnectionStrings = [pscustomobject]@{ Default = 'not-a-connection-string' }
    Jwt = [pscustomobject]@{ Key = $jwtKey }
}
Assert-Result $false $malformed 'malformed connection string rejected'

Write-Host 'PASS: installer configuration recovery tests completed.'
exit 0
