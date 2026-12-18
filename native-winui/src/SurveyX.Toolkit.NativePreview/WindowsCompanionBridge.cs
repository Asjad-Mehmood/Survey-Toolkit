using Microsoft.Win32;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using SurveyX.Toolkit.Infrastructure;

namespace SurveyX.Toolkit.NativePreview;

internal sealed record CompanionCandidate(string Id, string Name, string Folder, string Exe, string? Version,
    bool Legacy = false, string? Series = null, CadCompatibility Compatibility = CadCompatibility.Unknown)
{
    public string Path => System.IO.Path.Combine(Folder, Exe);
    public override string ToString() => Name + " · " + (Version ?? "version unknown");
}
internal sealed record CompanionScan(IReadOnlyList<CompanionCandidate> Candidates, bool Incomplete);
internal sealed record LaunchReview(CompanionCandidate Candidate, string Sha256, string? PublisherPin, string? LegacyScriptHash);
internal enum LaunchOutcome { Started, Changed, AlreadyRunning, Blocked, Failed }

/// <summary>Existing installations only. No registry-supplied commands, shell, package launch,
/// elevation, kill, DLL injection, Flutter process embedding or automatic sign-in.</summary>
internal static class WindowsCompanionBridge
{
    private const string HubKey = "{6F3B1C52-2B7E-4C0A-9E57-3E1D1B7C9A41}_is1";
    internal static bool SafeLocalPath(string path)
    {
        try
        {
            string? root = Path.GetPathRoot(path);
            return root is not null && Path.IsPathFullyQualified(path) && path.Length > 3 &&
                path[1] == ':' && path[2] == '\\' && new DriveInfo(root).DriveType == DriveType.Fixed &&
                PreviewUiPreferences.SafePath(path);
        }
        catch (Exception ex) when (AccessError(ex)) { return false; }
    }

    private static bool Under(string path, string root) => !string.IsNullOrWhiteSpace(root) &&
        (path.Equals(root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    private static bool SafeProgramFolder(string folder) =>
        ReadOnlyToolInventory.SafeFolder(folder) == folder && SafeLocalPath(folder) &&
        !Under(folder, PreviewPaths.Root) && !Under(folder, Path.GetTempPath()) &&
        !Under(folder, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));

    internal static CompanionScan Find(string id)
    {
        if (id is not ("auto-draft" or "folder-manager" or "roadpro-hub")) return new([], true);
        var candidates = new Dictionary<string, CompanionCandidate>(StringComparer.OrdinalIgnoreCase);
        bool incomplete = false;
        if (id == "roadpro-hub")
        {
            foreach (var view in Views())
            {
                try
                {
                    using var root = RegistryKey.OpenBaseKey(view.Hive, view.View);
                    using var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + HubKey);
                    if (key is not null) Add("RoadPro Hub", "RoadProHub.exe", Value(key, "InstallLocation"), Value(key, "DisplayVersion"));
                }
                catch (Exception ex) when (AccessError(ex)) { incomplete = true; }
            }
        }
        else
        {
            var rule = ReadOnlyToolInventory.Installers.Single(r => r.ToolId == id);
            var scan = new WindowsToolInventory().ReadRegistrations(rule.RegistryKey);
            incomplete = scan.Incomplete;
            foreach (var entry in scan.Entries)
                Add(id == "auto-draft" ? "Auto Drafting" : "Project Folder Manager", rule.ExeNames[0], entry.Folder, entry.DisplayVersion);
            if (id == "folder-manager" && candidates.Count == 0)
            {
                string legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Survey Toolkit", "apps", "Project Folder Manager");
                if (ReviewLegacy(legacy) is { } old) candidates.TryAdd(old.Path, old);
            }
        }
        return new(candidates.Values.ToArray(), incomplete);

        void Add(string name, string exe, string? rawFolder, string? rawVersion)
        {
            string? folder = ReadOnlyToolInventory.SafeFolder(rawFolder);
            if (folder is null || !SafeProgramFolder(folder)) { incomplete = true; return; }
            string path = Path.Combine(folder, exe);
            if (!File.Exists(path)) return;
            if (!TryReadPe(path, out var version, out _)) { incomplete = true; return; }
            string? registered = ReadOnlyToolInventory.VersionText(rawVersion);
            if (registered is not null && version is not null && VersionKey(registered) != VersionKey(version))
            { incomplete = true; return; }
            var item = new CompanionCandidate(id, name, folder, exe, version ?? registered);
            if (candidates.TryGetValue(path, out var prior) && prior.Version != item.Version) incomplete = true;
            else candidates[path] = item;
        }
    }

    private static string VersionKey(string value)
    {
        var parts = value.Split('.').ToList();
        while (parts.Count < 4) parts.Add("0");
        return string.Join(".", parts);
    }

    internal static CompanionCandidate? ReviewLegacy(string selected)
    {
        try
        {
            string? folder = ReadOnlyToolInventory.SafeFolder(selected);
            if (folder is null || !SafeProgramFolder(folder)) return null;
            string hta = Path.Combine(folder, "Project_Folder_Manager.hta");
            string exe = Path.Combine(folder, "Project_Folder_Manager.exe");
            if (!SafeLocalPath(hta) || !TryReadPe(exe, out _, out _)) return null;
            using var stream = new FileStream(hta, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] bytes = new byte[(int)Math.Min(stream.Length, 400 * 1024)];
            stream.ReadExactly(bytes);
            var m = Regex.Match(System.Text.Encoding.Latin1.GetString(bytes),
                @"PROJECT FOLDER MANAGER\s+v(\d+(?:\.\d+){0,3})(?![\d.])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
            if (!m.Success || ReadOnlyToolInventory.VersionText(m.Groups[1].Value) is not { } version) return null;
            return new("folder-manager", "Project Folder Manager (legacy copy)", folder, "Project_Folder_Manager.exe", version, Legacy: true);
        }
        catch (Exception ex) when (AccessError(ex) || ex is RegexMatchTimeoutException) { return null; }
    }

    internal static bool TryReadPe(string path, out string? version, out bool x64)
    {
        version = null; x64 = false;
        try
        {
            if (!SafeLocalPath(path)) return false;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length is < 64 or > 1024L * 1024 * 1024) return false;
            Span<byte> dos = stackalloc byte[64];
            file.ReadExactly(dos);
            int offset = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(dos[60..]);
            if (dos[0] != 'M' || dos[1] != 'Z' || offset < 64 || offset > 1024 * 1024 || offset > file.Length - 6) return false;
            file.Position = offset;
            Span<byte> signature = stackalloc byte[6];
            file.ReadExactly(signature);
            if (!signature[..4].SequenceEqual("PE\0\0"u8)) return false;
            x64 = signature[4] == 0x64 && signature[5] == 0x86;
            var info = FileVersionInfo.GetVersionInfo(path);
            version = ReadOnlyToolInventory.VersionText(info.ProductVersion) ?? ReadOnlyToolInventory.VersionText(info.FileVersion);
            return true;
        }
        catch (Exception ex) when (AccessError(ex)) { return false; }
    }

    private static bool StillKnown(CompanionCandidate item)
    {
        if (!SafeProgramFolder(item.Folder)) return false;
        if (item.Legacy) return ReviewLegacy(item.Folder)?.Version == item.Version;
        var scan = item.Id == "autocad" ? WindowsRoadProDiagnostics.FindCad() : Find(item.Id);
        return !scan.Incomplete && scan.Candidates.Any(c =>
            c.Path.Equals(item.Path, StringComparison.OrdinalIgnoreCase) && c.Version == item.Version &&
            c.Series == item.Series && c.Compatibility == item.Compatibility);
    }

    internal static LaunchReview? Review(CompanionCandidate item)
    {
        if (PreviewBootDiagnostics.Enabled || !StillKnown(item) ||
            (item.Id == "autocad" && item.Compatibility != CadCompatibility.SupportedSeries)) return null;
        try
        {
            if (!TryReadPe(item.Path, out _, out _)) return null;
            using var stream = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is < 64 or > 1024L * 1024 * 1024) return null;
            string hash = Convert.ToHexString(SHA256.HashData(stream));
            string? pin = item.Id == "auto-draft" && WindowsPublisherTrust.HasApprovedAutoDraftPublisher
                ? WindowsPublisherTrust.VerifyApprovedAutoDraft(item.Path, stream.SafeFileHandle.DangerousGetHandle()) : null;
            string? scriptHash = null;
            if (item.Legacy)
            {
                string script = Path.Combine(item.Folder, "Project_Folder_Manager.hta");
                if (!SafeLocalPath(script)) return null;
                using var scriptFile = new FileStream(script, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (scriptFile.Length is <= 0 or > 16 * 1024 * 1024) return null;
                scriptHash = Convert.ToHexString(SHA256.HashData(scriptFile));
            }
            return new(item, hash, pin, scriptHash);
        }
        catch (Exception ex) when (AccessError(ex)) { return null; }
    }

    internal static LaunchOutcome Launch(LaunchReview reviewed, string? oneUseCode, CancellationToken token, Func<bool>? authorized)
    {
        var item = reviewed.Candidate;
        if (PreviewBootDiagnostics.Enabled || !StillKnown(item)) return LaunchOutcome.Changed;
        if (oneUseCode is not null && (item.Id != "auto-draft" || reviewed.PublisherPin is null ||
            oneUseCode.Length != 64 || !oneUseCode.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))) return LaunchOutcome.Blocked;
        try
        {
            if (IsRunning(item.Exe)) return LaunchOutcome.AlreadyRunning;
            if (!TryReadPe(item.Path, out _, out _)) return LaunchOutcome.Changed;
            using var stream = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is < 64 or > 1024L * 1024 * 1024 ||
                Convert.ToHexString(SHA256.HashData(stream)) != reviewed.Sha256 ||
                !SafeProgramFolder(item.Folder)) return LaunchOutcome.Changed;
            if (oneUseCode is not null && WindowsPublisherTrust.VerifyApprovedAutoDraft(item.Path,
                    stream.SafeFileHandle.DangerousGetHandle()) != reviewed.PublisherPin) return LaunchOutcome.Blocked;
            using var legacy = item.Legacy ? new FileStream(Path.Combine(item.Folder, "Project_Folder_Manager.hta"),
                FileMode.Open, FileAccess.Read, FileShare.Read) : null;
            if (legacy is not null && (!SafeLocalPath(legacy.Name) || legacy.Length is <= 0 or > 16 * 1024 * 1024 ||
                Convert.ToHexString(SHA256.HashData(legacy)) != reviewed.LegacyScriptHash)) return LaunchOutcome.Changed;
            token.ThrowIfCancellationRequested();
            if (oneUseCode is not null && authorized?.Invoke() != true) return LaunchOutcome.Blocked;
            var start = new ProcessStartInfo { FileName = item.Path, WorkingDirectory = item.Folder, UseShellExecute = false };
            if (oneUseCode is not null) start.ArgumentList.Add("--signin-code=" + oneUseCode);
            using var process = Process.Start(start);
            return process is null ? LaunchOutcome.Failed : LaunchOutcome.Started;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode is 5 or 740 or 1260 or 4551) { return LaunchOutcome.Blocked; }
        catch (Exception ex) when (AccessError(ex)) { return LaunchOutcome.Failed; }
    }

    internal static bool IsRunning(string exe)
    {
        try
        {
            var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
            try { return processes.Length != 0; }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        catch (Exception ex) when (AccessError(ex)) { return true; }
    }

    internal static IEnumerable<(RegistryHive Hive, RegistryView View)> Views()
    {
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in Environment.Is64BitOperatingSystem ? new[] { RegistryView.Registry64, RegistryView.Registry32 } : new[] { RegistryView.Registry32 })
            yield return (hive, view);
    }
    internal static string? Value(RegistryKey key, string name) =>
        key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string text &&
        text.Length <= 1100 && !text.Any(char.IsControl) ? text : null;
    internal static bool AccessError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or
        System.Security.SecurityException or System.ComponentModel.Win32Exception or NotSupportedException or InvalidOperationException;
}
