using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Automation;
using GameNet.Accounts.Security;

namespace GameNet.Accounts.LauncherInspector;

internal static class Program
{
    private const int MaximumWindows = 30;
    private const int MaximumControls = 600;
    private const int MaximumDepth = 12;
    private delegate bool EnumWindowsCallback(IntPtr windowHandle, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr windowHandle, out uint processId);
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr windowHandle);

    private static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("This diagnostic tool runs on Windows only.");
            return 10;
        }

        if (args.Length != 2)
        {
            Console.Error.WriteLine("Usage: GameNet.Accounts.LauncherInspector.exe <process-name-without-exe> <approved-signer-sha256>");
            return 11;
        }

        var processName = args[0].Trim();
        var expectedPin = NormalizePin(args[1]);
        if (string.IsNullOrWhiteSpace(processName)
            || processName.Length > 80
            || processName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || expectedPin.Length != 64)
        {
            Console.Error.WriteLine("Process name or approved SHA-256 pin is invalid.");
            return 12;
        }

        var processes = Process.GetProcessesByName(processName);
        if (processes.Length == 0)
        {
            Console.Error.WriteLine($"No running process named '{processName}' was found.");
            return 20;
        }

        var reports = new List<ProcessReport>();
        foreach (var process in processes)
        {
            using (process)
            {
                string executablePath;
                try
                {
                    executablePath = process.MainModule?.FileName
                        ?? throw new InvalidOperationException("Process image path is unavailable.");
                }
                catch (Exception exception) when (
                    exception is InvalidOperationException
                        or System.ComponentModel.Win32Exception
                        or NotSupportedException)
                {
                    continue;
                }

                bool signerMatches;
                try
                {
                    signerMatches = AuthenticodeVerifier.VerifySignerPin(executablePath, expectedPin);
                }
                catch (Exception exception) when (
                    exception is CryptographicException
                        or System.ComponentModel.Win32Exception
                        or IOException
                        or UnauthorizedAccessException)
                {
                    signerMatches = false;
                }

                if (!signerMatches)
                {
                    reports.Add(new ProcessReport(process.Id, Path.GetFileName(executablePath), "signature_not_approved", []));
                    continue;
                }

                var handles = EnumerateWindows(process.Id);
                var windows = new List<WindowReport>();
                var remaining = MaximumControls;
                foreach (var handle in handles.Take(MaximumWindows))
                {
                    try
                    {
                        var root = AutomationElement.FromHandle(handle);
                        if (root is null) continue;
                        var controls = new List<ControlReport>();
                        InspectTree(root, 0, controls, ref remaining);
                        windows.Add(new WindowReport($"0x{handle.ToInt64():X}", controls));
                    }
                    catch (ElementNotAvailableException) { }
                    catch (InvalidOperationException) { }
                }

                reports.Add(new ProcessReport(process.Id, Path.GetFileName(executablePath), "signature_approved", windows));
            }
        }

        var report = new InspectorReport(
            DateTimeOffset.UtcNow,
            processName,
            "No control Name, Value, window text, account name, email, password or OTP is read.",
            reports);
        Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return reports.Any(item => item.SignatureStatus == "signature_approved") ? 0 : 30;
    }

    private static List<IntPtr> EnumerateWindows(int processId)
    {
        var result = new List<IntPtr>();
        EnumWindows((windowHandle, _) =>
        {
            if (!IsWindowVisible(windowHandle)) return true;
            GetWindowThreadProcessId(windowHandle, out var ownerProcessId);
            if (ownerProcessId == (uint)processId) result.Add(windowHandle);
            return result.Count < MaximumWindows;
        }, IntPtr.Zero);
        return result;
    }

    private static void InspectTree(AutomationElement element, int depth, List<ControlReport> output, ref int remaining)
    {
        if (remaining <= 0 || depth > MaximumDepth) return;
        remaining--;
        try
        {
            var current = element.Current;
            var type = current.ControlType;
            if (type == ControlType.Edit || type == ControlType.Button || type == ControlType.ComboBox
                || type == ControlType.CheckBox || type == ControlType.RadioButton || type == ControlType.Document)
            {
                // Deliberately do not query Name, ValuePattern, LegacyIAccessible.Value or text content.
                var bounds = current.BoundingRectangle;
                output.Add(new ControlReport(type.ProgrammaticName, current.AutomationId ?? string.Empty,
                    current.ClassName ?? string.Empty, current.IsPassword, current.IsEnabled,
                    bounds.Left, bounds.Top, bounds.Width, bounds.Height));
            }

            var walker = TreeWalker.ControlViewWalker;
            var child = walker.GetFirstChild(element);
            while (child is not null && remaining > 0)
            {
                var next = walker.GetNextSibling(child);
                try { InspectTree(child, depth + 1, output, ref remaining); }
                catch (ElementNotAvailableException) { }
                child = next;
            }
        }
        catch (ElementNotAvailableException) { }
        catch (InvalidOperationException) { }
    }

    private static string NormalizePin(string value) =>
        new string(value.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();

    private sealed record InspectorReport(DateTimeOffset CapturedAtUtc, string ProcessName,
        string PrivacyNote, IReadOnlyList<ProcessReport> Processes);
    private sealed record ProcessReport(int ProcessId, string ImageName, string SignatureStatus,
        IReadOnlyList<WindowReport> Windows);
    private sealed record WindowReport(string WindowHandle, IReadOnlyList<ControlReport> Controls);
    private sealed record ControlReport(string ControlType, string AutomationId, string ClassName,
        bool IsPassword, bool IsEnabled, double Left, double Top, double Width, double Height);
}
