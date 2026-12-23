# Pure acceptance-helper regression tests; no Windows SCM operations are performed.
[CmdletBinding()]
param()
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $PSScriptRoot 'Test-AttendanceSystemInstaller.ps1'), [ref]$tokens, [ref]$errors)
if ($errors.Count) { throw 'Acceptance script has parse errors.' }
$node = $ast.Find({ param($n)
    $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
    $n.Name -eq 'Assert-AttendanceServiceStatePreserved'
}, $true)
if ($null -eq $node) { throw 'Service assertion helper not found.' }
. ([scriptblock]::Create($node.Extent.Text))
function New-Snapshot {
    [pscustomobject]@{
        Services = @('AttendanceSystemApi', 'AttendanceSystemWorker', 'AttendanceSystemPostgres') | ForEach-Object {
            [pscustomobject]@{ Name = $_; Exists = $true; Status = 'Running'; StartType = 'Automatic';
                DisplayName = $_; PathName = "C:\AttendanceSystem\$_.exe"; StartName = 'LocalSystem'; DependsOn = @('dependency') }
        }
        OwnedServiceNames = @('AttendanceSystemApi', 'AttendanceSystemPostgres', 'AttendanceSystemWorker')
    }
}
$count = 0
$original = New-Snapshot
Assert-AttendanceServiceStatePreserved $original (New-Snapshot) 'Unchanged'
$count++
$stopped = New-Snapshot
$stopped.Services | ForEach-Object { $_.Status = 'Stopped' }
Assert-AttendanceServiceStatePreserved $original $stopped 'Stopped services retain registration'
$count++
foreach ($index in 0..2) {
    foreach ($property in @('Exists', 'StartType', 'DisplayName', 'PathName', 'StartName', 'DependsOn')) {
        $changed = New-Snapshot
        if ($property -eq 'Exists') { $changed.Services[$index].Exists = $false }
        elseif ($property -eq 'DependsOn') { $changed.Services[$index].DependsOn = @('other') }
        else { $changed.Services[$index].$property = 'changed' }
        $caught = $false
        try { Assert-AttendanceServiceStatePreserved $original $changed 'Mutation' }
        catch {
            if ($_.Exception.Message -notlike 'Mutation*') { throw }
            $caught = $true
        }
        if (-not $caught) { throw "Missed $property mutation for service $index." }
        $count++
    }
}
$changed = New-Snapshot
$changed.OwnedServiceNames += 'UnexpectedService'
$caught = $false
try { Assert-AttendanceServiceStatePreserved $original $changed 'Owned services' }
catch {
    if ($_.Exception.Message -notlike 'Owned services created or removed*') { throw }
    $caught = $true
}
if (-not $caught) { throw 'Missed unexpected owned service.' }
$count++
Write-Host "[PASS] $count acceptance service-state checks (pure local tests)."
