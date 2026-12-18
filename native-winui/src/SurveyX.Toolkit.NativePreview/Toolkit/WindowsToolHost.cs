using System.Diagnostics;
using Microsoft.Win32;
using SurveyX.Toolkit.Tools;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>The engine's view of Windows: the registry (read only), running and waiting for installers, whether a
/// program is open, and Start menu shortcuts (lib/src/toolkit/installer.dart's Windows part).</summary>
internal sealed class WindowsToolHost : IRegistryReader, IProcessHost
{
    public IReadOnlyDictionary<string, string>? Read(string key)
    {
        int slash = key.IndexOf('\\');
        if (slash <= 0) return null;
        string hive = key[..slash], path = key[(slash + 1)..];
        RegistryHive? h = hive.ToUpperInvariant() switch
        {
            "HKCU" or "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
            "HKLM" or "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine,
            _ => null,
        };
        if (h is null) return null;
        // 64-bit view first, then 32-bit: installers write to either
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(h.Value, view);
                using var k = root.OpenSubKey(path, writable: false);
                if (k is null) continue;
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string name in k.GetValueNames())
                    if (k.GetValue(name) is { } v && v is string or int or long) values[name] = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)!;
                return values;
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        return null;
    }

    public async Task<int> RunAndWaitAsync(string exe, IReadOnlyList<string> args, CancellationToken token)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        foreach (string a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info) ?? throw new InvalidOperationException("The installer did not start.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromMinutes(10));
        await p.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        return p.ExitCode;
    }

    public Task<bool> IsRunningAsync(string exeName)
    {
        string name = Path.GetFileNameWithoutExtension(exeName);
        var found = Process.GetProcessesByName(name);
        bool running = found.Length > 0;
        foreach (var p in found) p.Dispose();
        return Task.FromResult(running);
    }

    public async Task MakeShortcutAsync(string link, string target, string folder)
    {
        static string Q(string s) => s.Replace("'", "''", StringComparison.Ordinal);
        string script = $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{Q(link)}');$s.TargetPath='{Q(target)}';$s.WorkingDirectory='{Q(folder)}';$s.Save()";
        var info = new ProcessStartInfo("powershell") { UseShellExecute = false, CreateNoWindow = true };
        foreach (string a in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) info.ArgumentList.Add(a);
        using var p = Process.Start(info) ?? throw new InvalidOperationException("PowerShell did not start.");
        await p.WaitForExitAsync().ConfigureAwait(false);
        if (p.ExitCode != 0) throw new InvalidOperationException("The shortcut could not be made.");
    }

    /// <summary>Starts a program on its own, in its folder.</summary>
    public static Task StartDetached(string program, IReadOnlyList<string> args, string folder)
    {
        var info = new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = folder };
        foreach (string a in args) info.ArgumentList.Add(a);
        Process.Start(info)?.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>Opens a web page in the user's browser (only the website's and GitHub's).</summary>
    public static bool OpenInBrowser(string url)
    {
        if (!SiteHosts.IsAllowedUrl(url)) return false;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        return true;
    }
}
