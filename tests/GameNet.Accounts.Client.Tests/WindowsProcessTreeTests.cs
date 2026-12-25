using System.Diagnostics;
using System.IO;
using GameNet.Accounts.Client;
using Xunit;

namespace GameNet.Accounts.Client.Tests;

public sealed class WindowsProcessTreeTests
{
    [Fact]
    public void DisposingManagedTree_StopsRootAndChildProcesses()
    {
        var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var powerShellPath = Path.Combine(windowsDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        Assert.True(File.Exists(powerShellPath), "Windows PowerShell 5.1 is required for this Windows process-tree test.");

        var markerPath = Path.Combine(Path.GetTempPath(), $"gamenet-child-{Guid.NewGuid():N}.pid");
        var escapedPowerShellPath = powerShellPath.Replace("'", "''", StringComparison.Ordinal);
        var escapedMarkerPath = markerPath.Replace("'", "''", StringComparison.Ordinal);
        var script =
            $"$child=Start-Process -FilePath '{escapedPowerShellPath}' " +
            "-ArgumentList '-NoProfile -Command Start-Sleep -Seconds 30' -PassThru; " +
            $"[IO.File]::WriteAllText('{escapedMarkerPath}', [string]$child.Id); " +
            "Start-Sleep -Seconds 1";
        var arguments = $"-NoLogo -NoProfile -NonInteractive -Command \"{script}\"";

        WindowsProcessTree? tree = null;
        var childProcessId = 0;
        var rootProcessId = 0;
        try
        {
            tree = WindowsProcessTree.Start(powerShellPath, arguments);
            rootProcessId = tree.RootProcess.Id;
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (!File.Exists(markerPath) && DateTime.UtcNow < deadline) Thread.Sleep(100);

            Assert.True(File.Exists(markerPath), "The managed child process did not start.");
            Assert.True(int.TryParse(File.ReadAllText(markerPath), out childProcessId));
            Assert.True(WaitForExit(rootProcessId, TimeSpan.FromSeconds(5)),
                "The launcher root process did not exit naturally.");
            Assert.True(IsRunning(childProcessId), "The child process should remain after the launcher exits.");
            Assert.True(tree.ActiveProcessCount > 0, "The job should still report the child process as active.");
        }
        finally
        {
            tree?.Dispose();
            if (File.Exists(markerPath)) File.Delete(markerPath);
        }

        Assert.True(WaitForExit(rootProcessId, TimeSpan.FromSeconds(8)), "The root process survived job disposal.");
        Assert.True(WaitForExit(childProcessId, TimeSpan.FromSeconds(8)), "A child process survived job disposal.");
    }

    private static bool IsRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException) { return false; }
    }

    private static bool WaitForExit(int processId, TimeSpan timeout)
    {
        if (processId <= 0) return true;
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (!IsRunning(processId)) return true;
            Thread.Sleep(100);
        }
        return !IsRunning(processId);
    }
}
