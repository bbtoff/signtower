using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Installateur du client, proposé et signé par ce serveur. Chaque PC retient la clé publique à sa première connexion :
/// un autre ordinateur du réseau ne peut donc pas lui faire installer un programme.
/// </summary>
class Release(string setup, string keyFile)
{
    public readonly string Version = typeof(Release).Assembly.GetName().Version!.ToString(3);
    readonly Lock gate = new();
    RSA? key;
    object? manifest;

    RSA Key
    {
        get
        {
            lock (gate)
            {
                if (key is not null) return key;
                var k = RSA.Create(3072);
                if (File.Exists(keyFile)) k.ImportFromPem(File.ReadAllText(keyFile));
                else { Directory.CreateDirectory(Path.GetDirectoryName(keyFile)!); File.WriteAllText(keyFile, k.ExportPkcs8PrivateKeyPem()); }
                return key = k;
            }
        }
    }
    public string PublicKey => Convert.ToBase64String(Key.ExportSubjectPublicKeyInfo());

    public object? Manifest()
    {
        if (!File.Exists(setup)) return null;
        var k = Key;
        lock (gate)
        {
            if (manifest is not null) return manifest; // l'installateur ne change qu'avec le serveur, qui redémarre alors
            using var f = File.OpenRead(setup);
            var sha = Convert.ToHexString(SHA256.HashData(f));
            return manifest = new { version = Version, sha, size = f.Length, signature = Convert.ToBase64String(k.SignData(Encoding.UTF8.GetBytes($"SignTower Client\n{Version}\n{sha}\n{f.Length}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pss)) };
        }
    }
}
