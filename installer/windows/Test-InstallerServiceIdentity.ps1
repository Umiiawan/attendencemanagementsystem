# Cross-platform tests for Windows service executable identity and PostgreSQL registration parsing.
# These tests do not claim Windows SCM or NTFS execution; those remain in Test-InstallerServiceLifecycle.ps1.
[CmdletBinding()]
param()

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'InstallerServices.ps1')

function Assert-NoThrow([scriptblock]$Action, [string]$Name) {
    try {
        & $Action | Out-Null
    } catch {
        throw "FAILED: $Name threw $($_.Exception.Message)"
    }
    Write-Host "[PASS] $Name"
}

function Assert-Throws([scriptblock]$Action, [string]$Name) {
    try {
        & $Action | Out-Null
    } catch {
        Write-Host "[PASS] $Name"
        return
    }
    throw "FAILED: $Name did not throw."
}

$apiExpected = 'C:\Program Files\Attendance System\Api\AttendanceSystem.Api.exe'
$apiLower = 'c:\program files\attendance system\api\attendancesystem.api.exe'
$pgCtlExpected = 'C:\Program Files\Attendance System\PostgreSQL\pgsql\bin\pg_ctl.exe'
$pgDataExpected = 'C:\ProgramData\Attendance System\PostgreSQL\data'
$pgValid = '"' + $pgCtlExpected + '" runservice -N "AttendanceSystemPostgres" -D "' + $pgDataExpected + '"'

Assert-NoThrow { Assert-AttendanceServiceExecutableIdentity -CommandLine ('"' + $apiExpected + '" --contentRoot "C:\Program Files\Attendance System\Api"') -ExpectedExecutable $apiExpected -Label 'API' } 'quoted executable path with spaces and arguments'
Assert-NoThrow { Assert-AttendanceServiceExecutableIdentity -CommandLine ('"' + $apiLower + '" --contentRoot "C:\Program Files\Attendance System\Api"') -ExpectedExecutable $apiExpected -Label 'API' } 'case-insensitive normalized executable path'
Assert-NoThrow { Assert-AttendanceServiceExecutableIdentity -CommandLine 'C:\AttendanceSystem\Api\AttendanceSystem.Api.exe --contentRoot C:\AttendanceSystem\Api' -ExpectedExecutable 'C:\AttendanceSystem\Api\AttendanceSystem.Api.exe' -Label 'API' } 'unquoted executable path without spaces'
Assert-NoThrow { Assert-AttendanceServiceExecutableIdentity -CommandLine ('"' + $apiExpected + '" --one --two value') -ExpectedExecutable $apiExpected -Label 'API' } 'legitimate executable arguments'

Assert-Throws { Assert-AttendanceServiceExecutableIdentity -CommandLine ('"C:\Windows\System32\notepad.exe" --target "' + $apiExpected + '"') -ExpectedExecutable $apiExpected -Label 'API' } 'expected executable only inside an argument'
Assert-Throws { Assert-AttendanceServiceExecutableIdentity -CommandLine ('"' + $apiExpected + '.bak"') -ExpectedExecutable $apiExpected -Label 'API' } 'executable suffix mismatch'
Assert-Throws { Assert-AttendanceServiceExecutableIdentity -CommandLine ('"C:\Program Files\Attendance System\Api\MyAttendanceSystem.Api.exe"') -ExpectedExecutable $apiExpected -Label 'API' } 'executable prefix mismatch'
Assert-Throws { Assert-AttendanceServiceExecutableIdentity -CommandLine ($apiExpected + ' --contentRoot "C:\Program Files\Attendance System\Api"') -ExpectedExecutable $apiExpected -Label 'API' } 'ambiguous unquoted executable path containing spaces'
Assert-Throws { Assert-AttendanceServiceExecutableIdentity -CommandLine '"C:\Program Files\Attendance System\Api\AttendanceSystem.Api.exe --contentRoot' -ExpectedExecutable $apiExpected -Label 'API' } 'unterminated executable quote'
Assert-Throws { Assert-AttendanceServiceExecutableIdentity -CommandLine '' -ExpectedExecutable $apiExpected -Label 'API' } 'empty command line'
Assert-Throws { Assert-AttendanceServiceExecutableIdentity -CommandLine 'AttendanceSystem.Api.exe' -ExpectedExecutable $apiExpected -Label 'API' } 'relative executable path'

Assert-NoThrow { Assert-AttendancePostgresServiceRegistration -CommandLine $pgValid -ExpectedExecutable $pgCtlExpected -ExpectedDataDirectory $pgDataExpected -ExpectedServiceName 'AttendanceSystemPostgres' } 'valid pg_ctl register command line'
$pgCase = '"' + $pgCtlExpected.ToLowerInvariant() + '" runservice -N "attendancesystempostgres" -D "' + $pgDataExpected.ToLowerInvariant() + '"'
Assert-NoThrow { Assert-AttendancePostgresServiceRegistration -CommandLine $pgCase -ExpectedExecutable $pgCtlExpected -ExpectedDataDirectory $pgDataExpected -ExpectedServiceName 'AttendanceSystemPostgres' } 'case-insensitive PostgreSQL identity and data directory'
$pgOptional = $pgValid + ' -e "Attendance System" -w -t 60 -s -o "-D C:\NotTheDataDirectory"'
Assert-NoThrow { Assert-AttendancePostgresServiceRegistration -CommandLine $pgOptional -ExpectedExecutable $pgCtlExpected -ExpectedDataDirectory $pgDataExpected -ExpectedServiceName 'AttendanceSystemPostgres' } 'optional PostgreSQL service arguments with -D inside -o'

Assert-Throws { Assert-AttendancePostgresServiceRegistration -CommandLine ($pgValid.Replace('PostgreSQL\data', 'PostgreSQL\data-other')) -ExpectedExecutable $pgCtlExpected -ExpectedDataDirectory $pgDataExpected -ExpectedServiceName 'AttendanceSystemPostgres' } 'PostgreSQL data-directory mismatch'
Assert-Throws { Assert-AttendancePostgresServiceRegistration -CommandLine ($pgValid.Replace(' -D "' + $pgDataExpected + '"', '')) -ExpectedExecutable $pgCtlExpected -ExpectedDataDirectory $pgDataExpected -ExpectedServiceName 'AttendanceSystemPostgres' } 'PostgreSQL missing data-directory argument'
Assert-Throws { Assert-AttendancePostgresServiceRegistration -CommandLine ($pgValid + ' -D "' + $pgDataExpected + '"') -ExpectedExecutable $pgCtlExpected -ExpectedDataDirectory $pgDataExpected -ExpectedServiceName 'AttendanceSystemPostgres' } 'PostgreSQL duplicate data-directory argument'
Assert-Throws { Assert-AttendancePostgresServiceRegistration -CommandLine $pgValid -ExpectedExecutable $pgCtlExpected -ExpectedDataDirectory $pgDataExpected -ExpectedServiceName 'OtherService' } 'PostgreSQL service-name mismatch'
Assert-Throws { Assert-AttendancePostgresServiceRegistration -CommandLine ($pgValid + ' --unexpected') -ExpectedExecutable $pgCtlExpected -ExpectedDataDirectory $pgDataExpected -ExpectedServiceName 'AttendanceSystemPostgres' } 'PostgreSQL unexpected argument'
Assert-Throws { Assert-AttendancePostgresServiceRegistration -CommandLine ('"C:\Windows\System32\notepad.exe" runservice -N "AttendanceSystemPostgres" -D "' + $pgDataExpected + '" -o "' + $pgCtlExpected + '"') -ExpectedExecutable $pgCtlExpected -ExpectedDataDirectory $pgDataExpected -ExpectedServiceName 'AttendanceSystemPostgres' } 'PostgreSQL expected executable only inside an argument'

Write-Host 'PASS: installer service identity tests completed.'
exit 0
