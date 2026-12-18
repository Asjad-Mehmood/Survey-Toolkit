using Microsoft.Win32;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Explicit, read-only local inventory. No registry enumeration outside the fixed keys,
/// process execution, network, full-drive search or feed-controlled paths.</summary>
internal sealed class WindowsToolInventory : IToolInventorySource
{
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";
    private static IEnumerable<(RegistryHive Hive, RegistryView View)> Views()
    {
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in Environment.Is64BitOperatingSystem
            ? new[] { RegistryView.Registry64, RegistryView.Registry32 }
            : new[] { RegistryView.Registry32 })
            yield return (hive, view);
    }

    public RegistrationScan ReadRegistrations(string productKey)
    {
        if (!ReadOnlyToolInventory.Installers.Any(r => r.RegistryKey == productKey)) return new([], true);
        var found = ImmutableArray.CreateBuilder<ToolRegistration>();
        bool incomplete = false;
        foreach (var (hive, view) in Views())
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(Uninstall + productKey, writable: false);
                if (key is null) continue;
                string? folder = StringValue(key, "InstallLocation");
                if (string.IsNullOrWhiteSpace(folder))
                {
                    using var own = root.OpenSubKey(@"Software\" + productKey, writable: false);
                    if (own is not null) folder = StringValue(own, "InstallDir");
                }
                found.Add(new(StringValue(key, "DisplayVersion"), folder));
            }
            catch (Exception ex) when (AccessError(ex)) { incomplete = true; }
        }
        return new(found.ToImmutable(), incomplete);
    }

    private static string? StringValue(RegistryKey key, string name) =>
        key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string value && value.Length <= 1100 ? value : null;

    public FileScan ReadExecutable(string safeFolder, string knownExeName)
    {
        if (ReadOnlyToolInventory.SafeFolder(safeFolder) != safeFolder ||
            !ReadOnlyToolInventory.Installers.Any(r => r.ExeNames.Contains(knownExeName))) return new(false, null, true);
        string file = Path.Combine(safeFolder, knownExeName);
        try
        {
            if (!SafeLocalFile(file)) return new(false, null, true);
            if ((File.GetAttributes(file) & FileAttributes.Directory) != 0) return new(false, null, true);
            // Confirm a PE file header without loading or launching the executable.
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length is < 64 or > 1024L * 1024 * 1024) return new(false, null, true);
            Span<byte> header = stackalloc byte[64];
            input.ReadExactly(header);
            int offset = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(header[60..]);
            if (header[0] != 'M' || header[1] != 'Z' || offset < 64 || offset > 1024 * 1024 || offset > input.Length - 4)
                return new(false, null, true);
            input.Position = offset;
            Span<byte> signature = stackalloc byte[4];
            input.ReadExactly(signature);
            if (!signature.SequenceEqual("PE\0\0"u8)) return new(false, null, true);
            var version = FileVersionInfo.GetVersionInfo(file);
            string? observed = ReadOnlyToolInventory.VersionText(version.ProductVersion) ??
                ReadOnlyToolInventory.VersionText(version.FileVersion);
            return new(true, observed, observed is null);
        }
        catch (FileNotFoundException) { return new(false, null, false); }
        catch (DirectoryNotFoundException) { return new(false, null, false); }
        catch (Exception ex) when (AccessError(ex)) { return new(false, null, true); }
    }

    public LegacyToolScan ReadLegacyFolderManager()
    {
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(folder)) return new(false, null, true);
        string file = Path.Combine(folder, "Survey Toolkit", "apps", "Project Folder Manager", "Project_Folder_Manager.hta");
        return ReadBoundedHeader(file, 400 * 1024, @"PROJECT FOLDER MANAGER\s+v(\d+(?:\.\d+){0,3})(?![\d.])");
    }

    public LegacyToolScan ReadRoadPro()
    {
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrEmpty(folder)) return new(false, null, true);
        string contents = Path.Combine(folder, "Autodesk", "ApplicationPlugins", "RoadPro.bundle", "Contents");
        return ReadBoundedHeader(Path.Combine(contents, "RoadPro.lsp"), 8192, @"Version\s*:\s*(\d+(?:\.\d+){0,3})(?![\d.])");
    }

    private static LegacyToolScan ReadBoundedHeader(string file, int maximum, string pattern)
    {
        try
        {
            if (!SafeLocalFile(file)) return new(false, null, true);
            using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length <= 0) return new(false, null, true);
            byte[] bytes = new byte[(int)Math.Min(input.Length, maximum)];
            input.ReadExactly(bytes);
            string head = Encoding.Latin1.GetString(bytes);
            var match = Regex.Match(head, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
            string? version = match.Success ? ReadOnlyToolInventory.VersionText(match.Groups[1].Value) : null;
            return new(true, version, version is null);
        }
        catch (FileNotFoundException) { return new(false, null, false); }
        catch (DirectoryNotFoundException) { return new(false, null, false); }
        catch (Exception ex) when (AccessError(ex) || ex is RegexMatchTimeoutException)
        { return new(false, null, true); }
    }

    public AutoCadEvidence ReadAutoCadEvidence()
    {
        bool incomplete = false;
        foreach (var (hive, view) in Views())
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(@"Software\Autodesk\AutoCAD", writable: false);
                if (key is not null && key.SubKeyCount > 0) return AutoCadEvidence.RegistryPresent;
            }
            catch (Exception ex) when (AccessError(ex)) { incomplete = true; }
        }
        return incomplete ? AutoCadEvidence.Unknown : AutoCadEvidence.NotFound;
    }

    private static bool SafeLocalFile(string path)
    {
        // Refuse UNC, substituted network drives and existing reparse points. Reading this
        // metadata is not equivalent to Authenticode verification or approval to execute.
        if (!Path.IsPathFullyQualified(path) || path.Length < 4 || path[1] != ':' || path[2] != '\\')
            return false;
        string? drive = Path.GetPathRoot(path);
        return drive is not null && new DriveInfo(drive).DriveType == DriveType.Fixed && PreviewUiPreferences.SafePath(path);
    }
    private static bool AccessError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException
        or System.Security.SecurityException or System.ComponentModel.Win32Exception or NotSupportedException;
}
