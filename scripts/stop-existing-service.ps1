[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()]
    [string]$ServiceName = "GameNetAccountsServer",

    [ValidateRange(1, 300)]
    [int]$TimeoutSeconds = 60
)

$ErrorActionPreference = "Stop"

try {
    # A fresh installation has no GameNet service to stop. That is a valid state.
    $service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if ($null -eq $service) {
        Write-Output "No existing service named '$ServiceName' was found; continuing installation."
        exit 0
    }

    $service.Refresh()
    $stoppedStatus = [System.ServiceProcess.ServiceControllerStatus]::Stopped
    $startPendingStatus = [System.ServiceProcess.ServiceControllerStatus]::StartPending
    $stopPendingStatus = [System.ServiceProcess.ServiceControllerStatus]::StopPending
    $runningStatus = [System.ServiceProcess.ServiceControllerStatus]::Running

    if ($service.Status -eq $stoppedStatus) {
        Write-Output "Service '$ServiceName' is already stopped."
        exit 0
    }

    if ($service.Status -eq $startPendingStatus) {
        $service.WaitForStatus($runningStatus, [TimeSpan]::FromSeconds($TimeoutSeconds))
        $service.Refresh()
    }

    if ($service.Status -ne $stopPendingStatus -and $service.Status -ne $stoppedStatus) {
        Stop-Service -InputObject $service -Force -ErrorAction Stop
    }

    $service.WaitForStatus($stoppedStatus, [TimeSpan]::FromSeconds($TimeoutSeconds))
    $service.Refresh()

    if ($service.Status -ne $stoppedStatus) {
        throw "The service did not reach the Stopped state. Current state: $($service.Status)."
    }

    Write-Output "Service '$ServiceName' stopped successfully."
    exit 0
}
catch {
    [Console]::Error.WriteLine(
        ("Could not stop GameNet service '{0}': {1}" -f $ServiceName, $_.Exception.Message)
    )
    exit 1
}
