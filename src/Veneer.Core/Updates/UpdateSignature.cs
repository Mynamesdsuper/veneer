using System.Security.Cryptography;
using System.Text;

namespace Veneer.Core.Updates;

/// <summary>
/// The signature that lets Veneer install a release by itself. The author signs, on their own PC, a short text naming
/// the version, the zip's file name and the zip's SHA-256 (ECDSA P-256, SHA-256, IEEE P1363 format); the base64
/// signature is uploaded next to the zip as <c>&lt;zip&gt;.sig</c>. Veneer rebuilds that text from the version it
/// expects and the bytes it downloaded, so a valid signature for another release, or for an older one, never matches.
/// </summary>
public static class UpdateSignature
{
    /// <summary>
    /// The public half of the author's release key (SubjectPublicKeyInfo, base64), made with
    /// <c>tools/release-signing</c> on 2026-12-04. The private half never leaves the author's PC.
    /// </summary>
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEYMREe+cGc9pDwOqma9ZNAEh/PSK/p2of6PF3dKeIPaSHJ6PVIlAchm32E38ZpW4mdcYmZZbWoHI+mqVHY3bkvg==";

    /// <summary>The release zip's name, as the release workflow writes it.</summary>
    public static string ZipName(Version version) => $"Veneer-{version.ToString(3)}-win-x64.zip";

    /// <summary>The release asset's address, built from the version (never taken from GitHub's answer).</summary>
    public static string DownloadUrl(Version version, string file) =>
        $"https://github.com/Mynamesdsuper/veneer/releases/download/v{version.ToString(3)}/{file}";

    /// <summary>The exact bytes that are signed.</summary>
    public static byte[] Message(Version version, string zipName, ReadOnlySpan<byte> sha256) =>
        Encoding.UTF8.GetBytes($"veneer-update-v1\n{version.ToString(3)}\n{zipName}\n{Convert.ToHexStringLower(sha256)}\n");

    /// <summary>Signs a release (tools/release-signing, and tests). Returns the text of the <c>.sig</c> file.</summary>
    public static string Sign(ECDsa key, Version version, string zipName, ReadOnlySpan<byte> sha256) =>
        Convert.ToBase64String(key.SignData(Message(version, zipName, sha256), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

    /// <summary>
    /// True only when <paramref name="signature"/> (the <c>.sig</c> file's text) was made by the key in
    /// <paramref name="publicKey"/> for exactly this version, file name and hash. Any malformed input is false.
    /// </summary>
    public static bool Verify(string publicKey, Version version, string zipName, ReadOnlySpan<byte> sha256, string? signature)
    {
        if (string.IsNullOrWhiteSpace(publicKey) || string.IsNullOrWhiteSpace(signature) || signature.Length > 1024)
            return false;
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            if (key.KeySize != 256)
                return false;
            return key.VerifyData(Message(version, zipName, sha256), Convert.FromBase64String(signature.Trim()),
                HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            return false;
        }
    }
}
