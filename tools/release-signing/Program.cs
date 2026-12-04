using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Veneer.Core.Updates;

// The release key and the .sig files that let Veneer install a release by itself. See README.md.
//   release-signing keygen [<key file>]          make the key pair (once), print the public half
//   release-signing sign <zip> [<key file>]      write <zip>.sig, checked against the key built into Veneer
string defaultKey = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".veneer", "release-key.pem");

try
{
    return args switch
    {
        ["keygen"] => Keygen(defaultKey),
        ["keygen", var file] => Keygen(file),
        ["sign", var zip] => Sign(zip, defaultKey),
        ["sign", var zip, var file] => Sign(zip, file),
        _ => Usage(),
    };
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
{
    Console.Error.WriteLine($"error: {e.Message}");
    return 1;
}

static int Usage()
{
    Console.Error.WriteLine("usage: release-signing keygen [<key file>] | sign <Veneer-X.Y.Z-win-x64.zip> [<key file>]");
    return 2;
}

static int Keygen(string file)
{
    file = Path.GetFullPath(file);
    if (File.Exists(file))
    {
        Console.Error.WriteLine($"error: {file} already exists. A new key would stop installed copies from accepting updates.");
        return 1;
    }

    if (InsideGitRepository(file))
    {
        Console.Error.WriteLine($"error: {file} is inside a git repository. Keep the private key out of every repository.");
        return 1;
    }

    string password = Password("New password for the key (at least 12 characters): ");
    if (password.Length < 12)
    {
        Console.Error.WriteLine("error: the password is shorter than 12 characters.");
        return 1;
    }

    if (Password("Type it again: ") != password)
    {
        Console.Error.WriteLine("error: the two passwords differ.");
        return 1;
    }

    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var pbe = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 600_000);
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
    using (var writer = new StreamWriter(stream))
        writer.Write(key.ExportEncryptedPkcs8PrivateKeyPem(password, pbe));

    Console.WriteLine($"Private key written to {file} (encrypted with your password).");
    Console.WriteLine("Keep a copy of the file and the password somewhere safe: without both, no update can be signed.");
    Console.WriteLine();
    Console.WriteLine("Public key, for UpdateSignature.PublicKey in src/Veneer.Core/Updates/UpdateSignature.cs:");
    Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    return 0;
}

static int Sign(string zip, string file)
{
    var match = Regex.Match(Path.GetFileName(zip), @"^Veneer-(\d{1,5}\.\d{1,5}\.\d{1,5})-win-x64\.zip\z");
    if (!match.Success)
    {
        Console.Error.WriteLine("error: the zip must be named Veneer-X.Y.Z-win-x64.zip, as the release workflow names it.");
        return 1;
    }

    var version = Version.Parse(match.Groups[1].Value);
    string name = UpdateSignature.ZipName(version);
    byte[] hash;
    using (var stream = File.OpenRead(zip))
        hash = SHA256.HashData(stream);

    using var key = ECDsa.Create();
    try
    {
        key.ImportFromEncryptedPem(File.ReadAllText(file), Password($"Password for {Path.GetFullPath(file)}: "));
    }
    catch (CryptographicException)
    {
        Console.Error.WriteLine("error: wrong password, or the file is not a release key.");
        return 1;
    }
    string signature = UpdateSignature.Sign(key, version, name, hash);

    // A key other than the one built into Veneer would sign releases that no installed copy accepts. Debug builds
    // of Veneer also accept VENEER_UPDATE_TEST_KEY, for trying the whole update in a sandbox with a throwaway key.
    string publicKey = Environment.GetEnvironmentVariable("VENEER_UPDATE_TEST_KEY") is { Length: > 0 } test ? test : UpdateSignature.PublicKey;
    if (publicKey != UpdateSignature.PublicKey)
        Console.WriteLine("Test signature: checked against VENEER_UPDATE_TEST_KEY, not the key built into Veneer.");
    if (!UpdateSignature.Verify(publicKey, version, name, hash, signature))
    {
        Console.Error.WriteLine(publicKey.Length == 0
            ? "error: Veneer has no public key built in yet (UpdateSignature.PublicKey is empty)."
            : "error: this key is not the one built into Veneer (UpdateSignature.PublicKey).");
        return 1;
    }

    File.WriteAllText(zip + ".sig", signature + "\n");
    Console.WriteLine($"Signed {name} ({Convert.ToHexStringLower(hash)}): {zip}.sig");
    return 0;
}

static string Password(string prompt)
{
    Console.Write(prompt);
    if (Console.IsInputRedirected)
        return Console.ReadLine() ?? "";
    var text = new System.Text.StringBuilder();
    for (var k = Console.ReadKey(intercept: true); k.Key != ConsoleKey.Enter; k = Console.ReadKey(intercept: true))
    {
        if (k.Key == ConsoleKey.Backspace)
        {
            if (text.Length > 0)
                text.Length--;
        }
        else if (!char.IsControl(k.KeyChar))
        {
            text.Append(k.KeyChar);
        }
    }

    Console.WriteLine();
    return text.ToString();
}

static bool InsideGitRepository(string file)
{
    for (var dir = new DirectoryInfo(Path.GetDirectoryName(file)!); dir is not null; dir = dir.Parent)
        if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")))
            return true;
    return false;
}
