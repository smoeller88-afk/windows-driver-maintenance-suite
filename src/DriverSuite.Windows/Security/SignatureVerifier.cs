using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using DriverSuite.Core.Inf;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;
using DriverSuite.Core.Security;
using DriverSuite.Windows.Native;
using Microsoft.Win32.SafeHandles;

namespace DriverSuite.Windows.Security;

public sealed record SignatureCheck(bool Valid, SignatureState State, string? Signer, string Message, int? ErrorCode = null);

/// <summary>
/// Prüft Signaturen über die Windows-Vertrauensprüfung (WinVerifyTrust):
/// Authenticode von Downloads (CAB/EXE), Katalogsignatur von Treiberpaketen und
/// die Zugehörigkeit jeder Paketdatei zum signierten Katalog (Manipulationsschutz).
/// </summary>
[SupportedOSPlatform("windows")]
public static class SignatureVerifier
{
    /// <summary>Authenticode-Prüfung einer signierten Datei (z. B. heruntergeladene CAB).</summary>
    public static SignatureCheck VerifyFile(string path)
    {
        var rc = VerifyEmbedded(path);
        if (rc != 0) return new(false, SignatureState.Invalid, null, $"Signaturprüfung fehlgeschlagen: {Describe(rc)}", rc);
        string? signer = null;
        try
        {
#pragma warning disable SYSLIB0057
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            signer = cert.Subject;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException) { }
        return new(true, SignatureState.TrustedSigned, signer, "Gültige Signatur.");
    }

    /// <summary>
    /// Vollständige Prüfung eines entpackten Treiberpakets:
    /// 1. Katalogdatei laut INF vorhanden, 2. Katalogsignatur gültig und vertrauenswürdig,
    /// 3. INF und alle in SourceDisksFiles genannten Dateien sind im Katalog enthalten.
    /// </summary>
    public static SignatureCheck VerifyDriverPackage(string infPath, OsInfo os)
    {
        InfDriverPackage pkg;
        try { pkg = InfDriverPackage.Load(infPath); }
        catch (Exception ex) { return new(false, SignatureState.Invalid, null, "INF-Datei nicht lesbar: " + ex.Message); }

        var catName = pkg.CatalogFileFor(os);
        if (string.IsNullOrWhiteSpace(catName))
            return new(false, SignatureState.Unsigned, null, "Die INF verweist auf keine Katalogdatei – unsigniertes Paket.");
        var dir = Path.GetDirectoryName(Path.GetFullPath(infPath))!;
        var catPath = Path.Combine(dir, catName);
        if (!File.Exists(catPath))
            return new(false, SignatureState.Unsigned, null, $"Katalogdatei {catName} fehlt – Paket unvollständig.");

        var rc = VerifyEmbedded(catPath);
        if (rc != 0) return new(false, SignatureState.Invalid, null, $"Katalogsignatur ungültig: {Describe(rc)}", rc);

        var (signer, ekus) = ReadCatalogSigner(catPath);
        var state = SignerClassifier.Classify(true, signer, ekus);

        // Mitgliedschaft prüfen: INF selbst + alle Quelldateien
        var files = new List<string> { Path.GetFileName(infPath) };
        files.AddRange(pkg.GetSourceFiles(os));
        foreach (var name in files.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var filePath = FindPackageFile(dir, name);
            if (filePath is null)
                return new(false, SignatureState.Invalid, signer, $"Paketdatei {name} fehlt – Paket unvollständig oder beschädigt.");
            var member = VerifyCatalogMember(catPath, filePath);
            if (member != 0)
                return new(false, SignatureState.Invalid, signer, $"Datei {name} ist nicht durch den Katalog abgedeckt oder wurde verändert ({Describe(member)}).", member);
        }
        return new(true, state, signer, $"{SignerClassifier.Describe(state)} – {files.Count} Datei(en) gegen den Katalog geprüft.");
    }

    private static string? FindPackageFile(string dir, string name)
    {
        var direct = Path.Combine(dir, name);
        if (File.Exists(direct)) return direct;
        // Dateien können laut SourceDisksNames in Unterordnern liegen.
        return Directory.EnumerateFiles(dir, Path.GetFileName(name), new EnumerationOptions { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseInsensitive }).FirstOrDefault();
    }

    private static (string? Signer, IReadOnlyList<string> Ekus) ReadCatalogSigner(string catPath)
    {
        try
        {
            var cms = new SignedCms();
            cms.Decode(File.ReadAllBytes(catPath));
            var cert = cms.SignerInfos.Count > 0 ? cms.SignerInfos[0].Certificate : null;
            if (cert is null) return (null, []);
            var ekus = cert.Extensions.OfType<X509EnhancedKeyUsageExtension>()
                .SelectMany(e => e.EnhancedKeyUsages.Cast<System.Security.Cryptography.Oid>())
                .Select(o => o.Value ?? "").ToList();
            return (cert.Subject, ekus);
        }
        catch (System.Security.Cryptography.CryptographicException) { return (null, []); }
    }

    private static int VerifyEmbedded(string path)
    {
        var pathPtr = Marshal.StringToHGlobalUni(path);
        var fileInfo = new WinTrust.WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WinTrust.WINTRUST_FILE_INFO>(), pcwszFilePath = pathPtr };
        var infoPtr = Marshal.AllocHGlobal(Marshal.SizeOf(fileInfo));
        try
        {
            Marshal.StructureToPtr(fileInfo, infoPtr, false);
            var data = NewData(WinTrust.WTD_CHOICE_FILE, infoPtr);
            var action = WinTrust.WINTRUST_ACTION_GENERIC_VERIFY_V2;
            var rc = WinTrust.WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            data.dwStateAction = WinTrust.WTD_STATEACTION_CLOSE;
            WinTrust.WinVerifyTrust(IntPtr.Zero, ref action, ref data);
            return rc;
        }
        finally
        {
            Marshal.FreeHGlobal(infoPtr);
            Marshal.FreeHGlobal(pathPtr);
        }
    }

    /// <summary>Prüft, ob der (Authenticode-)Hash einer Datei im signierten Katalog enthalten ist.</summary>
    private static int VerifyCatalogMember(string catPath, string filePath)
    {
        // Kataloge verwenden SHA256 (aktuell) oder SHA1 (ältere Pakete).
        var last = unchecked((int)0x800B0100);
        foreach (var alg in new[] { "SHA256", null })
        {
            if (!WinTrust.CryptCATAdminAcquireContext2(out var hCatAdmin, IntPtr.Zero, alg, IntPtr.Zero, 0))
                continue;
            try
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                SafeFileHandle h = fs.SafeFileHandle;
                uint size = 0;
                WinTrust.CryptCATAdminCalcHashFromFileHandle2(hCatAdmin, h.DangerousGetHandle(), ref size, null, 0);
                if (size == 0) continue;
                var hash = new byte[size];
                if (!WinTrust.CryptCATAdminCalcHashFromFileHandle2(hCatAdmin, h.DangerousGetHandle(), ref size, hash, 0)) continue;
                var tag = Convert.ToHexString(hash);

                var catPtr = Marshal.StringToHGlobalUni(catPath);
                var tagPtr = Marshal.StringToHGlobalUni(tag);
                var memberPtr = Marshal.StringToHGlobalUni(filePath);
                var hashPtr = Marshal.AllocHGlobal(hash.Length);
                Marshal.Copy(hash, 0, hashPtr, hash.Length);
                var info = new WinTrust.WINTRUST_CATALOG_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf<WinTrust.WINTRUST_CATALOG_INFO>(),
                    pcwszCatalogFilePath = catPtr,
                    pcwszMemberTag = tagPtr,
                    pcwszMemberFilePath = memberPtr,
                    hMemberFile = h.DangerousGetHandle(),
                    pbCalculatedFileHash = hashPtr,
                    cbCalculatedFileHash = (uint)hash.Length,
                    hCatAdmin = hCatAdmin,
                };
                var infoPtr = Marshal.AllocHGlobal(Marshal.SizeOf(info));
                try
                {
                    Marshal.StructureToPtr(info, infoPtr, false);
                    var data = NewData(WinTrust.WTD_CHOICE_CATALOG, infoPtr);
                    var action = WinTrust.DRIVER_ACTION_VERIFY;
                    var rc = WinTrust.WinVerifyTrust(IntPtr.Zero, ref action, ref data);
                    data.dwStateAction = WinTrust.WTD_STATEACTION_CLOSE;
                    WinTrust.WinVerifyTrust(IntPtr.Zero, ref action, ref data);
                    if (rc == 0) return 0;
                    last = rc;
                }
                finally
                {
                    Marshal.FreeHGlobal(infoPtr);
                    Marshal.FreeHGlobal(hashPtr);
                    Marshal.FreeHGlobal(memberPtr);
                    Marshal.FreeHGlobal(tagPtr);
                    Marshal.FreeHGlobal(catPtr);
                }
            }
            finally
            {
                WinTrust.CryptCATAdminReleaseContext(hCatAdmin, 0);
            }
        }
        return last;
    }

    private static WinTrust.WINTRUST_DATA NewData(uint choice, IntPtr info) => new()
    {
        cbStruct = (uint)Marshal.SizeOf<WinTrust.WINTRUST_DATA>(),
        dwUIChoice = WinTrust.WTD_UI_NONE,
        fdwRevocationChecks = WinTrust.WTD_REVOKE_NONE,
        dwUnionChoice = choice,
        pInfo = info,
        dwStateAction = WinTrust.WTD_STATEACTION_VERIFY,
        // Offline-tauglich: keine Online-Sperrlistenabfrage erzwingen (sonst hängt die Prüfung ohne Internet).
        dwProvFlags = WinTrust.WTD_CACHE_ONLY_URL_RETRIEVAL | WinTrust.WTD_REVOCATION_CHECK_NONE,
    };

    public static string Describe(int hresult) => unchecked((uint)hresult) switch
    {
        0x800B0100 => "keine Signatur vorhanden (TRUST_E_NOSIGNATURE)",
        0x800B0101 => "Zertifikat abgelaufen (CERT_E_EXPIRED)",
        0x800B0109 => "Stammzertifikat nicht vertrauenswürdig (CERT_E_UNTRUSTEDROOT)",
        0x800B010C => "Zertifikat widerrufen (CERT_E_REVOKED)",
        0x80096010 => "Signatur ungültig / Datei verändert (TRUST_E_BAD_DIGEST)",
        0x800B0111 => "Herausgeber ausdrücklich nicht vertrauenswürdig (TRUST_E_EXPLICIT_DISTRUST)",
        0x800B0004 => "Herausgeber nicht vertrauenswürdig (TRUST_E_SUBJECT_NOT_TRUSTED)",
        0x80092003 => "Datei nicht gefunden (CRYPT_E_FILE_ERROR)",
        0x800B0003 => "Dateiformat nicht unterstützt (TRUST_E_SUBJECT_FORM_UNKNOWN)",
        0x80092026 => "Datei nicht im Katalog (CRYPT_E_SECURITY_SETTINGS)",
        var u => $"0x{u:X8}",
    };
}
