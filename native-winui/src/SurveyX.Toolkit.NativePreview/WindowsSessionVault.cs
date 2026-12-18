using System.Security.Cryptography;
using System.Text;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Current Windows user, current preview identity only. No plaintext fallback,
/// legacy token import, cached identity or permission. Not wired into the preview account state.
/// Same-user processes and administrator compromise are outside DPAPI's threat model.</summary>
internal sealed class WindowsSessionVault
{
    private const int MaxTokenBytes = 8192;
    private const int MaxCipherBytes = 32768;
    private static readonly byte[] Purpose = Encoding.UTF8.GetBytes("SurveyX.Toolkit.NativePreview.Session.v1");
    private readonly string _folder;
    private readonly string _file;
    private readonly object _gate = new();

    public WindowsSessionVault() : this(Path.Combine(PreviewPaths.Root, "Data", "Account")) { }

    // Constructed only from fixed application paths or the synthetic CI probe.
    private WindowsSessionVault(string folder)
    {
        _folder = folder;
        _file = Path.Combine(_folder, "session.v1.dpapi");
    }

    internal sealed class StoredToken(string? value)
    {
        public string? Value { get; } = value;
    }

    public ProtocolResult<StoredToken> Read()
    {
        lock (_gate)
        {
            byte[]? cipher = null, plain = null;
            try
            {
                if (!SafePaths()) return Failure<StoredToken>();
                using var stream = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (stream.Length is <= 0 or > MaxCipherBytes) return Failure<StoredToken>();
                cipher = new byte[checked((int)stream.Length)];
                stream.ReadExactly(cipher);
                plain = ProtectedData.Unprotect(cipher, Purpose, DataProtectionScope.CurrentUser);
                if (plain.Length is <= 0 or > MaxTokenBytes) return Failure<StoredToken>();
                var value = Encoding.ASCII.GetString(plain);
                return ValidToken(value)
                    ? new ProtocolResult<StoredToken>.Success(new(value)) : Failure<StoredToken>();
            }
            catch (FileNotFoundException) { return new ProtocolResult<StoredToken>.Success(new(null)); }
            catch (DirectoryNotFoundException) { return new ProtocolResult<StoredToken>.Success(new(null)); }
            catch (Exception ex) when (StorageError(ex)) { return Failure<StoredToken>(); }
            finally
            {
                if (plain is not null) CryptographicOperations.ZeroMemory(plain);
                if (cipher is not null) CryptographicOperations.ZeroMemory(cipher);
            }
        }
    }

    public ProtocolResult<Acknowledgement> Save(string token)
    {
        if (!ValidToken(token)) return new ProtocolResult<Acknowledgement>.Failure(ProtocolFailure.InvalidRequest);
        lock (_gate)
        {
            byte[]? plain = null, cipher = null;
            string? temp = null;
            try
            {
                if (!SafePaths()) return Failure<Acknowledgement>();
                Directory.CreateDirectory(_folder);
                if (!SafePaths()) return Failure<Acknowledgement>();
                plain = Encoding.ASCII.GetBytes(token);
                cipher = ProtectedData.Protect(plain, Purpose, DataProtectionScope.CurrentUser);
                if (cipher.Length is <= 0 or > MaxCipherBytes) return Failure<Acknowledgement>();
                temp = Path.Combine(_folder, ".session-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(cipher);
                    stream.Flush(flushToDisk: true);
                }
                if (!SafePaths()) return Failure<Acknowledgement>();
                File.Move(temp, _file, overwrite: true);
                temp = null;
                return new ProtocolResult<Acknowledgement>.Success(Acknowledgement.Accepted);
            }
            catch (Exception ex) when (StorageError(ex)) { return Failure<Acknowledgement>(); }
            finally
            {
                if (plain is not null) CryptographicOperations.ZeroMemory(plain);
                if (cipher is not null) CryptographicOperations.ZeroMemory(cipher);
                if (temp is not null)
                {
                    try { if (PreviewUiPreferences.SafePath(temp)) File.Delete(temp); }
                    catch (Exception ex) when (StorageError(ex)) { }
                }
            }
        }
    }

    public ProtocolResult<Acknowledgement> Clear()
    {
        lock (_gate)
        {
            try
            {
                if (!SafePaths()) return Failure<Acknowledgement>();
                File.Delete(_file);
                return new ProtocolResult<Acknowledgement>.Success(Acknowledgement.Accepted);
            }
            catch (DirectoryNotFoundException) { return new ProtocolResult<Acknowledgement>.Success(Acknowledgement.Accepted); }
            catch (Exception ex) when (StorageError(ex)) { return Failure<Acknowledgement>(); }
        }
    }

    private bool SafePaths() => PreviewUiPreferences.SafePath(_folder) && PreviewUiPreferences.SafePath(_file);
    private static bool ValidToken(string? token) => token is { Length: > 0 and <= MaxTokenBytes } &&
        token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~' or '+' or '/' or '=');
    private static bool StorageError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        System.Security.SecurityException or CryptographicException or PlatformNotSupportedException;
    private static ProtocolResult<T> Failure<T>() =>
        new ProtocolResult<T>.Failure(ProtocolFailure.SessionStorageUnavailable);

    /// <summary>Opt-in CI fixture only. Unique isolated directory, no live token or actual
    /// account store. Reports only pass/fail, verifies ciphertext and corruption rejection.</summary>
    internal static bool RunSyntheticProbe()
    {
        string folder = Path.Combine(PreviewPaths.Root, "Data", "ci-vault-" + Guid.NewGuid().ToString("N"));
        var vault = new WindowsSessionVault(folder);
        const string fixture = "fixture-only.SurveyX.protected-token";
        try
        {
            if (!PreviewUiPreferences.SafePath(folder) ||
                vault.Read() is not ProtocolResult<StoredToken>.Success { Value.Value: null } ||
                vault.Save(fixture) is not ProtocolResult<Acknowledgement>.Success ||
                vault.Read() is not ProtocolResult<StoredToken>.Success { Value.Value: fixture }) return false;
            byte[] protectedBytes = File.ReadAllBytes(vault._file);
            if (protectedBytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(fixture)) >= 0) return false;
            // The fixture is not the real vault. Destroy its contents and require rejection.
            File.WriteAllBytes(vault._file, [0x11, 0x22, 0x33]);
            if (vault.Read() is not ProtocolResult<StoredToken>.Failure) return false;
            return vault.Clear() is ProtocolResult<Acknowledgement>.Success &&
                vault.Read() is ProtocolResult<StoredToken>.Success { Value.Value: null };
        }
        catch (Exception ex) when (StorageError(ex)) { return false; }
        finally
        {
            _ = vault.Clear();
            try { if (PreviewUiPreferences.SafePath(folder) && Directory.Exists(folder)) Directory.Delete(folder); }
            catch (Exception ex) when (StorageError(ex)) { }
        }
    }
}
