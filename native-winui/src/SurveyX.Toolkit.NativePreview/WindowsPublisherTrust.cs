using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Authenticode validation is not publisher approval. Pin only independently approved
/// official signer certificate SHA-256 fingerprints in source; never trust a web feed or registry.
/// No publisher is approved yet, so native account-code transfer fails closed.</summary>
internal static class WindowsPublisherTrust
{
    private static readonly HashSet<string> ApprovedAutoDraftPins = new(StringComparer.Ordinal);
    internal static bool HasApprovedAutoDraftPublisher => ApprovedAutoDraftPins.Count != 0;
    internal static string? VerifyApprovedAutoDraft(string path, nint fileHandle)
    {
        if (!HasApprovedAutoDraftPublisher) return null;
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        var file = new TrustFile { Size = (uint)Marshal.SizeOf<TrustFile>(), Path = path, Handle = fileHandle };
        nint pointer = Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>());
        var data = new TrustData
        {
            Size = (uint)Marshal.SizeOf<TrustData>(), UIChoice = 2, RevocationChecks = 1, UnionChoice = 1,
            FileInfo = pointer, StateAction = 1, ProviderFlags = 0x1000 | 0x80 // cache-only, chain revocation excluding root
        };
        bool marshaled = false;
        try
        {
            Marshal.StructureToPtr(file, pointer, false);
            marshaled = true;
            if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) != 0 || data.StateData == 0) return null;
            var provider = WTHelperProvDataFromStateData(data.StateData);
            if (provider == 0) return null;
            var signer = WTHelperGetProvSignerFromChain(provider, 0, false, 0);
            if (signer == 0) return null;
            var cert = WTHelperGetProvCertFromChain(signer, 0);
            if (cert == 0) return null;
            var prefix = Marshal.PtrToStructure<ProviderCertPrefix>(cert);
            if (prefix.Certificate == 0) return null;
            using var certificate = new X509Certificate2(prefix.Certificate);
            string pin = certificate.GetCertHashString(HashAlgorithmName.SHA256);
            return ApprovedAutoDraftPins.Contains(pin) ? pin : null;
        }
        catch (Exception ex) when (ex is CryptographicException or DllNotFoundException or EntryPointNotFoundException or ArgumentException)
        { return null; }
        finally
        {
            try { if (data.StateData != 0) { data.StateAction = 2; _ = WinVerifyTrust(new IntPtr(-1), ref action, ref data); } }
            finally { if (marshaled) Marshal.DestroyStructure<TrustFile>(pointer); Marshal.FreeHGlobal(pointer); }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TrustFile
    {
        public uint Size;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        public nint Handle, KnownSubject;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public nint PolicyCallback, SipClient;
        public uint UIChoice, RevocationChecks, UnionChoice;
        public nint FileInfo;
        public uint StateAction;
        public nint StateData, UrlReference;
        public uint ProviderFlags, UIContext;
        public nint SignatureSettings;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProviderCertPrefix { public uint Size; public nint Certificate; }
    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern int WinVerifyTrust(nint hwnd, ref Guid action, ref TrustData data);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperProvDataFromStateData(nint state);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvSignerFromChain(nint data, uint index, [MarshalAs(UnmanagedType.Bool)] bool counter, uint count);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvCertFromChain(nint signer, uint index);
}
