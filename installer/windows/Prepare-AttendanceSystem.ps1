[CmdletBinding()]
param([string]$DataDir = '')
$ErrorActionPreference = 'Stop'
$names = @('AttendanceSystemApi', 'AttendanceSystemWorker')
foreach ($name in $names) {
    $service = Get-Service -Name $name -ErrorAction SilentlyContinue
    if ($null -eq $service) { continue }
    if ($service.Status -ne 'Stopped') {
        Stop-Service -Name $name -Force -ErrorAction SilentlyContinue
        try { $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(90)) }
        catch { throw "Service $name did not stop within 90 seconds. Close the application or restart Windows, then retry." }
    }
    $service.Refresh()
    if ($service.Status -ne 'Stopped') { throw "Service $name is still $($service.Status). Restart Windows and retry." }
}
exit 0
