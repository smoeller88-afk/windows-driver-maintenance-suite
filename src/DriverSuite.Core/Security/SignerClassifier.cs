using DriverSuite.Core.Matching;

namespace DriverSuite.Core.Security;

/// <summary>Bewertet Signaturinformationen eines Treiberkatalogs.</summary>
public static class SignerClassifier
{
    /// <summary>EKU "Windows Hardware Driver Verification" (WHQL).</summary>
    public const string WhqlEku = "1.3.6.1.4.1.311.10.3.5";
    /// <summary>EKU "Windows Hardware Driver Attested Verification" (Attestation-Signatur).</summary>
    public const string AttestedEku = "1.3.6.1.4.1.311.10.3.5.1";
    /// <summary>EKU "Windows Hardware Driver Extended Verification".</summary>
    public const string ExtendedEku = "1.3.6.1.4.1.311.10.3.39";

    public static SignatureState Classify(bool trustVerified, string? signerSubject, IEnumerable<string> ekus)
    {
        if (!trustVerified) return SignatureState.Invalid;
        var list = ekus.ToList();
        var microsoftSigner = signerSubject?.Contains("Microsoft Windows Hardware Compatibility Publisher", StringComparison.OrdinalIgnoreCase) == true
                              || signerSubject?.Contains("Microsoft Windows Third Party Component", StringComparison.OrdinalIgnoreCase) == true
                              || signerSubject?.Contains("O=Microsoft Corporation", StringComparison.OrdinalIgnoreCase) == true;
        if (list.Contains(WhqlEku) || (microsoftSigner && list.Contains(ExtendedEku))) return SignatureState.WhqlSigned;
        return SignatureState.TrustedSigned;
    }

    public static string Describe(SignatureState s) => s switch
    {
        SignatureState.WhqlSigned => "Microsoft-WHQL-signiert",
        SignatureState.TrustedSigned => "Gültig signiert (vertrauenswürdiger Herausgeber)",
        SignatureState.WindowsUpdateTrusted => "Über Windows Update (von Microsoft signiert)",
        SignatureState.NotVerified => "Noch nicht geprüft",
        SignatureState.Unsigned => "Nicht signiert",
        SignatureState.Invalid => "Signatur ungültig",
        _ => s.ToString(),
    };
}
