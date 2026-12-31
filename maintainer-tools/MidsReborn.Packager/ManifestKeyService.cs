using System.Security.Cryptography;
using System.Text;
using MidsReborn.Data;
using MidsReborn.UpdateCore;

namespace MidsReborn.Packager;

internal sealed record ManifestKeyInfo(string PrivateKeyPath, string PublicKeyPath,
    string KeyId, bool TrustedByCurrentBuild);

internal static class ManifestKeyService
{
    public const string LocalKeyFolderName = ".release-keys";
    private const string PublicKeysBegin = "// BEGIN PACKAGER PUBLIC KEYS";
    private const string PublicKeysEnd = "// END PACKAGER PUBLIC KEYS";

    public static async Task<ManifestKeyInfo> GenerateAsync(string repositoryRoot,
        string privateKeyPath, string passphrase, CancellationToken token)
    {
        if (passphrase.Length < 12)
            throw new InvalidDataException("Use a passphrase of at least 12 characters.");
        var repository = Path.GetFullPath(repositoryRoot);
        var privatePath = Path.GetFullPath(privateKeyPath);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var localKeys = Path.Combine(repository, LocalKeyFolderName);
        var insideRepository = privatePath.StartsWith(
            repository.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, comparison);
        var parent = Path.GetDirectoryName(privatePath)!;
        if (insideRepository)
        {
            if (!parent.Equals(localKeys, comparison))
                throw new InvalidDataException($"Inside the repository, save private keys directly in {LocalKeyFolderName}/.");
            var ignoreFile = Path.Combine(repository, ".gitignore");
            if (!File.Exists(ignoreFile) ||
                !File.ReadLines(ignoreFile).Any(line => line.Trim() == "/" + LocalKeyFolderName + "/"))
                throw new InvalidDataException($"Add /{LocalKeyFolderName}/ to the root .gitignore before saving a key there.");
            Directory.CreateDirectory(localKeys);
            if ((File.GetAttributes(localKeys) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"{LocalKeyFolderName}/ must be a real local folder, not a link.");
        }
        else if (!Directory.Exists(parent)) throw new DirectoryNotFoundException(parent);
        if (!privatePath.EndsWith(".pem", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a .pem filename for the private key.");
        var publicPath = Path.Combine(parent, Path.GetFileNameWithoutExtension(privatePath) + ".public.pem");
        if (File.Exists(privatePath) || File.Exists(publicPath))
            throw new IOException("A key file already exists at that location. Choose a new filename.");

        using var rsa = RSA.Create(3072);
        var parameters = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc,
            HashAlgorithmName.SHA256, 210_000);
        var privatePem = rsa.ExportEncryptedPkcs8PrivateKeyPem(passphrase, parameters);
        var publicPem = rsa.ExportSubjectPublicKeyInfoPem();
        var keyId = ReleaseManifestSigner.CreateKeyId(rsa);
        var privateCreated = false;
        var publicCreated = false;
        try
        {
            await using (var file = new FileStream(privatePath, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 4096, FileOptions.Asynchronous))
            {
                privateCreated = true;
                await using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
                    await writer.WriteAsync(privatePem.AsMemory(), token);
            }
            await using (var file = new FileStream(publicPath, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 4096, FileOptions.Asynchronous))
            {
                publicCreated = true;
                await using (var writer = new StreamWriter(file, new UTF8Encoding(false)))
                    await writer.WriteAsync(publicPem.AsMemory(), token);
            }
        }
        catch
        {
            if (privateCreated && File.Exists(privatePath)) File.Delete(privatePath);
            if (publicCreated && File.Exists(publicPath)) File.Delete(publicPath);
            throw;
        }
        return new ManifestKeyInfo(privatePath, publicPath, keyId,
            TrustedReleaseManifestKeyRegistry.Resolve(keyId) is not null);
    }

    public static async Task<ManifestKeyInfo> InspectAsync(string privateKeyPath,
        string passphrase, CancellationToken token)
    {
        var privatePath = Path.GetFullPath(privateKeyPath);
        using var rsa = RSA.Create();
        var pem = await File.ReadAllTextAsync(privatePath, token);
        if (string.IsNullOrEmpty(passphrase)) rsa.ImportFromPem(pem);
        else rsa.ImportFromEncryptedPem(pem, passphrase);
        var keyId = ReleaseManifestSigner.CreateKeyId(rsa);
        return new ManifestKeyInfo(privatePath, "", keyId,
            TrustedReleaseManifestKeyRegistry.Resolve(keyId) is not null);
    }

    public static async Task<string> RegisterPublicKeyAsync(string repositoryRoot,
        string publicKeyPath, string expectedKeyId, CancellationToken token)
    {
        var publicPem = await File.ReadAllTextAsync(Path.GetFullPath(publicKeyPath), token);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(publicPem);
        var keyId = ReleaseManifestSigner.CreateKeyId(rsa);
        if (!keyId.Equals(expectedKeyId, StringComparison.Ordinal))
            throw new InvalidDataException("The public key does not match the generated key ID.");
        await AddPublicKeyToRegistryAsync(repositoryRoot, rsa.ExportSubjectPublicKeyInfoPem(), keyId, token);
        return keyId;
    }

    public static async Task<string> RegisterExistingKeyAsync(string repositoryRoot,
        string privateKeyPath, string passphrase, CancellationToken token)
    {
        using var rsa = RSA.Create();
        var privatePem = await File.ReadAllTextAsync(Path.GetFullPath(privateKeyPath), token);
        if (string.IsNullOrEmpty(passphrase)) rsa.ImportFromPem(privatePem);
        else rsa.ImportFromEncryptedPem(privatePem, passphrase);
        var keyId = ReleaseManifestSigner.CreateKeyId(rsa);
        await AddPublicKeyToRegistryAsync(repositoryRoot, rsa.ExportSubjectPublicKeyInfoPem(), keyId, token);
        return keyId;
    }

    private static async Task AddPublicKeyToRegistryAsync(string repositoryRoot,
        string publicPem, string keyId, CancellationToken token)
    {
        var repository = Path.GetFullPath(repositoryRoot);
        if (!File.Exists(Path.Combine(repository, "MidsReborn.sln")))
            throw new InvalidDataException("Select the Mids solution folder before registering a public key.");
        var registryPath = Path.Combine(repository, "shared", "MidsReborn.Data",
            "TrustedReleaseManifestKeyRegistry.cs");
        var source = await File.ReadAllTextAsync(registryPath, token);
        var begin = source.IndexOf(PublicKeysBegin, StringComparison.Ordinal);
        var end = source.IndexOf(PublicKeysEnd, StringComparison.Ordinal);
        if (begin < 0 || end <= begin ||
            source.LastIndexOf(PublicKeysBegin, StringComparison.Ordinal) != begin ||
            source.LastIndexOf(PublicKeysEnd, StringComparison.Ordinal) != end)
            throw new InvalidDataException("The shared public-key registry has no unique Packager section.");
        var registered = source[begin..end];
        if (registered.Contains("[\"" + keyId + "\"]", StringComparison.Ordinal))
            return;
        if (source.Contains(keyId, StringComparison.Ordinal))
            throw new InvalidDataException("The key ID already appears outside the Packager section.");

        var newline = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = publicPem.Trim().Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var entry = "            [\"" + keyId + "\"] = \"\"\"" + newline +
                    string.Join(newline, lines.Select(line => "                " + line)) +
                    newline + "                \"\"\"," + newline;
        var insertAt = source.LastIndexOf('\n', end);
        if (insertAt < 0)
            throw new InvalidDataException("The shared public-key registry has an invalid Packager section.");
        var updated = source.Insert(insertAt + 1, entry);
        var temporary = registryPath + ".packager-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, updated, new UTF8Encoding(false), token);
            if (!string.Equals(await File.ReadAllTextAsync(registryPath, token), source, StringComparison.Ordinal))
                throw new IOException("The shared public-key registry changed during registration. Retry.");
            File.Move(temporary, registryPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
