using System.ComponentModel;
using System.IO.Compression;
using System.Net;
using System.Security;
using System.Security.Cryptography;

namespace SurveyX.Toolkit.Tools;

/// <summary>What a job is doing now, for the card's progress bar. Fraction 0..1 while downloading; null when it can't be measured.</summary>
public sealed record JobProgress(string Step, double? Fraction = null);

public sealed record JobResult
{
    public bool Ok { get; private init; }
    /// <summary>The tool is open: nothing was done, the user closes it and tries again.</summary>
    public bool Blocked { get; private init; }
    /// <summary>Windows itself refused to run the installer (Smart App Control or an app policy).</summary>
    public bool ByWindows { get; private init; }
    public required string Message { get; init; }
    /// <summary>The version found afterwards.</summary>
    public string? Version { get; private init; }

    public static JobResult Done(string message, string? version = null) => new() { Ok = true, Message = message, Version = version };
    public static JobResult Failed(string message, bool byWindows = false) => new() { Message = message, ByWindows = byWindows };
    public static JobResult BlockedBy(string message) => new() { Blocked = true, Message = message };
}

/// <summary>Programs on Windows: running an installer and waiting for it, seeing whether a program is
/// open, and making a Start menu shortcut. Tests pass a fake.</summary>
public interface IProcessHost
{
    /// <summary>Runs a program and waits for that process only (not a program it opens); its exit code.</summary>
    Task<int> RunAndWaitAsync(string exe, IReadOnlyList<string> args, CancellationToken token);
    /// <summary>Is a program with this file name (ExcelToKML.exe) running?</summary>
    Task<bool> IsRunningAsync(string exeName);
    Task MakeShortcutAsync(string link, string target, string folder);
}

/// <summary>Installing, updating and removing the tools the way the Flutter Toolkit does
/// (lib/src/toolkit/installer.dart): official download from the website or the owner's GitHub releases,
/// checked against its SHA-256; never over a program that is open; the official installer run with /S;
/// the job counts as done only when the new version is found afterwards. Every step goes into toolkit.log.</summary>
public sealed class ToolInstaller(Places places, IDetector detector, IProcessHost host, HttpMessageHandler? handler = null)
{
    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 5, ConnectTimeout = TimeSpan.FromSeconds(30) })
    { Timeout = Timeout.InfiniteTimeSpan };

    public long MaxDownloadBytes { get; init; } = 500L * 1024 * 1024;
    public TimeSpan WaitForUninstall { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>How long the new version may take to show after its installer has finished.</summary>
    public TimeSpan WaitForInstall { get; init; } = TimeSpan.FromSeconds(20);
    public TimeSpan PollEvery { get; init; } = TimeSpan.FromMilliseconds(500);

    private sealed class RefusedException(string message) : Exception(message);

    /// <summary>Windows refused to start a program because of an app policy: error 4551 (Application
    /// Control / Smart App Control) or 1260 (group policy).</summary>
    public static bool BlockedByWindows(Exception e) => e is Win32Exception w && (w.NativeErrorCode is 4551 or 1260 ||
        w.Message.Contains("application control policy", StringComparison.OrdinalIgnoreCase) ||
        w.Message.Contains("blocked by group policy", StringComparison.OrdinalIgnoreCase) ||
        w.Message.Contains("smart app control", StringComparison.OrdinalIgnoreCase));

    public static string WindowsBlockedText(string name) =>
        $"Windows blocked the {name} installer. Smart App Control (or your organisation's app policy) stops programs that aren't " +
        $"code-signed yet, and {name} isn't. On your own PC: Windows Security → App & browser control → Smart App Control settings → Off. " +
        "On a work PC, ask your IT to allow it. The Toolkit won't try this version again by itself.";

    // ------------------------------------------------------------------ install / update

    public async Task<JobResult> InstallAsync(FeedTool t, Installed? current = null, Action<JobProgress>? onProgress = null, CancellationToken token = default)
    {
        var progress = onProgress ?? (_ => { });
        string? from = current?.Version;
        Log($"{(from is null ? "install" : "update")} {t.Id} {from ?? "-"} -> {t.Version ?? "?"}");
        var dl = t.Download;
        if (dl is null || t.Version is null)
            return Fail($"The download for {t.Name} can't be checked just now, so it wasn't installed. Try again later.");
        if (!SiteHosts.IsAllowedDownload(dl.Url)) return Fail($"The download address for {t.Name} is not one the Toolkit trusts.");
        string? open = await OpenProgramAsync(t, current).ConfigureAwait(false);
        if (open is not null)
        {
            Log($"  blocked: {open} is running");
            return JobResult.BlockedBy(CloseFirst(t, open, from is null ? "Install" : "Update"));
        }
        string? file = null;
        try
        {
            progress(new JobProgress("Downloading", 0));
            file = await DownloadAsync(dl, f => progress(new JobProgress("Downloading", f)), token).ConfigureAwait(false);
            progress(new JobProgress("Installing"));
            switch (t.Install.Kind)
            {
                case "installer":
                    IReadOnlyList<string> args = t.Install.QuietArgs.IsEmpty ? ["/S"] : t.Install.QuietArgs;
                    int code = await host.RunAndWaitAsync(file, args, token).ConfigureAwait(false);
                    Log($"  installer exit {code}");
                    if (code != 0) throw new RefusedException($"The {t.Name} installer stopped (code {code}). Nothing else was changed.");
                    break;
                case "autocad-bundle":
                    InstallBundle(t, file);
                    break;
                case "zip":
                    await InstallZipAsync(t, file, current).ConfigureAwait(false);
                    break;
                default:
                    throw new RefusedException($"The Toolkit doesn't know how to install {t.Name}.");
            }
            progress(new JobProgress("Checking"));
            var found = await WaitForAsync(t, i => i.Found && Versions.Compare(i.Version!, t.Version) == 0, WaitForInstall, token).ConfigureAwait(false);
            if (found is null)
            {
                var now = await detector.FindAsync(t).ConfigureAwait(false);
                throw new RefusedException(now.Found
                    ? $"{t.Name} was installed, but the version found is {now.Version}, not {t.Version}."
                    : $"{t.Name} was installed, but it can't be found on this PC afterwards.");
            }
            Log($"  done: {found.Version}");
            if (current is { OldCopy: true }) RemoveOldCopy(t, current);
            return JobResult.Done(from is null ? $"{t.Name} {found.Version} is installed." : $"{t.Name} is updated to {found.Version}.", found.Version);
        }
        catch (RefusedException e) { return Fail(e.Message); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return Fail($"Installing {t.Name} was cancelled. Nothing else was changed."); }
        catch (Exception e) when (BlockedByWindows(e))
        {
            Log($"  blocked by Windows: {e.Message}");
            return JobResult.Failed(WindowsBlockedText(t.Name), byWindows: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or InvalidDataException or HttpRequestException)
        {
            return Fail($"{t.Name} could not be installed: {e.Message}");
        }
        finally
        {
            if (file is not null) TryDelete(file); // an installer may still hold it a moment; it is replaced next time
        }
    }

    private JobResult Fail(string message)
    {
        Log($"  failed: {message}");
        return JobResult.Failed(message);
    }

    private static string CloseFirst(FeedTool t, string running, string button) =>
        running.Equals("acad.exe", StringComparison.OrdinalIgnoreCase)
            ? $"Close AutoCAD and Civil 3D first (save your drawings), then press {button} again. {t.Name} loads the next time AutoCAD starts."
            : $"Close {t.Name} first, then press {button} again.";

    /// <summary>The tool's program, when it is running (installers close it by force).</summary>
    private async Task<string?> OpenProgramAsync(FeedTool t, Installed? current = null)
    {
        IEnumerable<string> names = t.Install.Kind switch
        {
            "installer" => [.. t.Install.Exe, .. current?.Program is { } p ? new[] { Path.GetFileName(p) } : []],
            "zip" => t.Install.Main is { } m ? [m] : [],
            // AutoCAD (Civil 3D and Map 3D run as acad.exe too) keeps the plugin it loaded at start-up
            "autocad-bundle" => ["acad.exe"],
            _ => [],
        };
        foreach (string n in names.Distinct(StringComparer.OrdinalIgnoreCase))
            if (await host.IsRunningAsync(n).ConfigureAwait(false)) return n;
        return null;
    }

    /// <summary>Downloads to the Toolkit's downloads folder, checking size and SHA-256 as it goes. A failed
    /// download leaves no .part file; a dropped connection or a timeout is told in plain words.</summary>
    private async Task<string> DownloadAsync(FeedDownload dl, Action<double?> onFraction, CancellationToken token)
    {
        Directory.CreateDirectory(places.Downloads);
        string name = new([.. Path.GetFileName(dl.File).Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '(' or ')' or '-' ? c : '_')]);
        if (name.Length == 0 || name.StartsWith('.')) name = "download" + name;
        string part = Path.Combine(places.Downloads, name + ".part");
        try { return await FetchAsync(dl, name, part, onFraction, token).ConfigureAwait(false); }
        catch (Exception e)
        {
            TryDelete(part); // held a moment by antivirus: the next download overwrites it
            if (e is HttpRequestException or TimeoutException or IOException && e is not RefusedException ||
                e is OperationCanceledException && !token.IsCancellationRequested)
            {
                Log($"  download failed: {e.Message}");
                throw new RefusedException("The download stopped before it finished. Check the internet connection, then press the button again. Nothing was installed.");
            }
            throw;
        }
    }

    private async Task<string> FetchAsync(FeedDownload dl, string name, string part, Action<double?> onFraction, CancellationToken token)
    {
        using var headers = CancellationTokenSource.CreateLinkedTokenSource(token);
        headers.CancelAfter(TimeSpan.FromSeconds(30));
        using var res = await _http.GetAsync(dl.Url, HttpCompletionOption.ResponseHeadersRead, headers.Token).ConfigureAwait(false);
        if (res.StatusCode != HttpStatusCode.OK) throw new RefusedException($"The download answered {(int)res.StatusCode}. Nothing was installed.");
        // after a redirect (GitHub hands releases to its file servers) the final address must still be HTTPS
        if (res.RequestMessage?.RequestUri is { } final && final.Scheme != Uri.UriSchemeHttps)
            throw new RefusedException("The download was sent somewhere that isn't secure, so it was stopped. Nothing was installed.");
        long? total = dl.Size ?? res.Content.Headers.ContentLength;
        long got = 0;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var input = await res.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
        await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true))
        {
            var buffer = new byte[128 * 1024];
            while (true)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
                idle.CancelAfter(TimeSpan.FromSeconds(60));
                int n = await input.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
                if (n == 0) break;
                got += n;
                if (got > MaxDownloadBytes) throw new RefusedException("The download is larger than expected, so it was stopped.");
                sha.AppendData(buffer, 0, n);
                await output.WriteAsync(buffer.AsMemory(0, n), token).ConfigureAwait(false);
                onFraction(total is > 0 ? Math.Clamp((double)got / total.Value, 0, 1) : null);
            }
            await output.FlushAsync(token).ConfigureAwait(false);
        }
        string sum = Convert.ToHexStringLower(sha.GetHashAndReset());
        Log($"  downloaded {got} bytes, sha256 {sum}");
        if (dl.Size is long size && got != size)
        {
            TryDelete(part);
            throw new RefusedException($"The download was incomplete ({got} of {size} bytes). Nothing was installed.");
        }
        if (sum != dl.Sha256)
        {
            TryDelete(part);
            throw new RefusedException("The download didn't match its SHA-256 checksum, so it was deleted and nothing was installed.");
        }
        string file = Path.Combine(places.Downloads, name);
        File.Move(part, file, overwrite: true);
        return file;
    }

    /// <summary>The files of a zip by their plain names (folders inside the zip and odd names ignored).</summary>
    private static Dictionary<string, byte[]> Unzip(string zipFile, IEnumerable<string> expected)
    {
        var output = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var zip = ZipFile.OpenRead(zipFile);
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\')) continue;
            string name = Path.GetFileName(entry.FullName.Replace('\\', '/'));
            if (name.Length == 0 || name.StartsWith('.')) continue;
            if (entry.Length > 64L * 1024 * 1024) throw new RefusedException("A file in the download is larger than expected. Nothing was installed.");
            using var s = entry.Open();
            using var m = new MemoryStream();
            s.CopyTo(m);
            output[name] = m.ToArray();
        }
        var missing = expected.Where(e => !output.ContainsKey(e)).ToArray();
        if (missing.Length > 0) throw new RefusedException($"The download is missing {string.Join(", ", missing)}. Nothing was installed.");
        return output;
    }

    private void InstallBundle(FeedTool t, string zipFile)
    {
        var files = Unzip(zipFile, t.Install.Files);
        string bundle = places.RoadProBundle, fresh = bundle + ".new";
        if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
        string contents = Path.Combine(fresh, "Contents");
        Directory.CreateDirectory(contents);
        foreach (string name in t.Install.Files) File.WriteAllBytes(Path.Combine(contents, name), files[name]);
        File.WriteAllText(Path.Combine(fresh, "PackageContents.xml"), PackageContents(t.Version!, t.Install.Main ?? "RoadPro.lsp"));
        SwapIn(fresh, bundle);
        Log($"  bundle in {bundle}");
    }

    /// <summary>Puts <paramref name="fresh"/> where <paramref name="target"/> is, keeping the old one until the new one is in place.</summary>
    private static void SwapIn(string fresh, string target)
    {
        string old = target + ".old";
        if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
        bool hadOld = Directory.Exists(target);
        if (hadOld) Directory.Move(target, old);
        try { Directory.Move(fresh, target); }
        catch
        {
            if (hadOld) Directory.Move(old, target);
            throw;
        }
        if (hadOld)
        {
            try { Directory.Delete(old, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // still open in AutoCAD: removed next time
        }
    }

    private async Task InstallZipAsync(FeedTool t, string zipFile, Installed? current)
    {
        var files = Unzip(zipFile, t.Install.Files);
        // an update goes where the tool is; a new install into the Toolkit's folder
        string folder = current?.Folder ?? places.FolderManager;
        Directory.CreateDirectory(folder);
        foreach (string name in t.Install.Files)
        {
            if (t.Install.Keep.Contains(name)) continue;
            File.WriteAllBytes(Path.Combine(folder, name), files[name]);
        }
        Log($"  unzipped into {folder} (kept {string.Join(", ", t.Install.Keep)})");
        if (SamePath(folder, places.FolderManager) && t.Install.Main is { } main)
        {
            try
            {
                Directory.CreateDirectory(places.StartMenu);
                await host.MakeShortcutAsync(Path.Combine(places.StartMenu, t.Name + ".lnk"), Path.Combine(folder, main), folder).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
            {
                Log($"  no Start menu shortcut: {e.Message}");
            }
        }
    }

    /// <summary>After Project Folder Manager 7 is installed over a 6.2 copy the Toolkit unzipped: that copy's
    /// program files and shortcut go; its settings file stays. A copy elsewhere is left as it is.</summary>
    private void RemoveOldCopy(FeedTool t, Installed old)
    {
        if (old.Folder is null || !SamePath(old.Folder, places.FolderManager))
        {
            Log($"  the old copy in {old.Folder} was not installed by the Toolkit: left as it is");
            return;
        }
        try
        {
            foreach (string name in BuiltInTools.FolderManagerZip.Files) TryDelete(Path.Combine(old.Folder, name));
            TryDelete(Path.Combine(places.StartMenu, t.Name + ".lnk"));
            DeleteIfEmpty(places.StartMenu);
            DeleteIfEmpty(old.Folder);
            Log("  the old copy is removed (its settings file is kept)");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log($"  the old copy could not be removed completely: {e.Message}");
        }
    }

    private async Task<Installed?> WaitForAsync(FeedTool t, Func<Installed, bool> test, TimeSpan limit, CancellationToken token)
    {
        var until = DateTime.UtcNow + limit;
        while (true)
        {
            var i = await detector.FindAsync(t).ConfigureAwait(false);
            if (test(i)) return i;
            if (DateTime.UtcNow > until) return null;
            await Task.Delay(PollEvery, token).ConfigureAwait(false);
        }
    }

    // ------------------------------------------------------------------ uninstall

    /// <summary>Whether the Toolkit can remove this copy (and if not, why).</summary>
    public string? CannotUninstall(FeedTool t, Installed i)
    {
        if (!i.Found) return $"{t.Name} is not installed.";
        if (i.OldCopy)
            return $"This is the old version {i.Version} of {t.Name}. Press Update to replace it with the new program, or delete its folder yourself if you no longer need it.";
        if (t.Install.Kind == "zip" && (i.Folder is null || !SamePath(i.Folder, places.FolderManager)))
            return $"This copy of {t.Name} was not installed by the Toolkit. Delete its folder yourself if you no longer need it.";
        if (t.Install.Kind == "installer" && (i.Folder is null || !File.Exists(Path.Combine(i.Folder, "Uninstall.exe"))))
            return $"{t.Name}'s uninstaller was not found. Remove it from Windows Settings → Apps.";
        return null;
    }

    public async Task<JobResult> UninstallAsync(FeedTool t, Installed current, CancellationToken token = default)
    {
        Log($"uninstall {t.Id} {current.Version}");
        if (CannotUninstall(t, current) is { } why) return Fail(why);
        if (await OpenProgramAsync(t).ConfigureAwait(false) is { } open) return JobResult.BlockedBy(CloseFirst(t, open, "Uninstall"));
        try
        {
            switch (t.Install.Kind)
            {
                case "installer":
                    // NSIS uninstallers hand over to a copy of themselves and return at once: wait until gone
                    int code = await host.RunAndWaitAsync(Path.Combine(current.Folder!, "Uninstall.exe"), ["/S"], token).ConfigureAwait(false);
                    Log($"  uninstaller exit {code}");
                    if (await WaitForAsync(t, i => !i.Found, WaitForUninstall, token).ConfigureAwait(false) is null)
                        throw new RefusedException($"{t.Name}'s uninstaller ran, but {t.Name} is still listed in Windows.");
                    break;
                case "autocad-bundle":
                    if (Directory.Exists(places.RoadProBundle)) Directory.Delete(places.RoadProBundle, recursive: true);
                    break;
                case "zip":
                    foreach (string name in t.Install.Files) TryDelete(Path.Combine(current.Folder!, name));
                    TryDelete(Path.Combine(places.StartMenu, t.Name + ".lnk"));
                    DeleteIfEmpty(current.Folder!);
                    break;
            }
            Log("  removed");
            bool kept = t.Install.Kind == "zip" && t.Install.Keep.Any(k => File.Exists(Path.Combine(current.Folder!, k)));
            return JobResult.Done($"{t.Name} is removed.{(kept ? " Your settings file is kept for next time." : "")}");
        }
        catch (RefusedException e) { return Fail(e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or OperationCanceledException)
        {
            return Fail($"{t.Name} could not be removed: {e.Message}");
        }
    }

    // ------------------------------------------------------------------ the log

    public void Log(string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(places.Log)!);
            if (File.Exists(places.Log) && new FileInfo(places.Log).Length > 1024 * 1024) File.Move(places.Log, places.Log + ".1", overwrite: true);
            File.AppendAllText(places.Log, $"{DateTimeOffset.Now:O} {line}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // a log that can't be written never stops a job
    }

    /// <summary>The AutoCAD bundle's description: load RoadPro.lsp at start-up, AutoCAD 2014 (R19.1) or newer.</summary>
    public static string PackageContents(string version, string main)
    {
        string v = SecurityElement.Escape(version), m = SecurityElement.Escape(main);
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <ApplicationPackage SchemaVersion="1.0" AppVersion="{v}" Name="RoadPro"
              Description="RoadPro, the road builder for AutoCAD. Installed by the Survey Toolkit."
              Author="SurveyX Digital" AutodeskProduct="AutoCAD" ProductType="Application"
              ProductCode="{"{"}6B1A3C52-2F0E-4E8B-9C41-52A7D3F0B1E4{"}"}" UpgradeCode="{"{"}0C5E9D17-8A4B-4F63-B2E1-7D9A6C3E5F20{"}"}">
              <CompanyDetails Name="SurveyX Digital" Url="https://www.surveyxdigital.com/roadpro" />
              <RuntimeRequirements OS="Win64" Platform="AutoCAD*" SeriesMin="R19.1" />
              <Components Description="RoadPro">
                <RuntimeRequirements OS="Win64" Platform="AutoCAD*" SeriesMin="R19.1" />
                <ComponentEntry AppName="RoadPro" Version="{v}" ModuleName="./Contents/{m}" AppDescription="RoadPro road builder" LoadOnAutoCADStartup="True" />
              </Components>
            </ApplicationPackage>

            """;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static void TryDelete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void DeleteIfEmpty(string folder)
    {
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }
}
