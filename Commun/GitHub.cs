using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SignTower;

record Edition(Version Version, string Url, string Sha, long Size);
/// <summary>GitHub refuse la clé : inutile de réessayer avec elle.</summary>
class KeyRefused(string message) : Exception(message);

/// <summary>
/// Versions publiées dans le dépôt GitHub privé. Aucun accès n'est livré avec SignTower : l'administrateur donne le sien, en lecture seule.
/// Windows le chiffre, dans un dossier réservé au système, aux administrateurs et au service.
/// </summary>
class GitHub(string dataDir, string root = "https://api.github.com")
{
    public const string Repository = "bbtoff/signtower";
    readonly string file = Path.Combine(dataDir, "cles", "github.bin");

    /// <summary>Dépôt public : aucune clé n'est demandée, et l'annonce de la version suffit.</summary>
    public bool Open { get; init; }
    public bool Ready => Open || File.Exists(file);
    public void Forget() => File.Delete(file);
    public void Save(string key)
    {
        var b = Encoding.UTF8.GetBytes(key);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, OperatingSystem.IsWindows() ? ProtectedData.Protect(b, null, DataProtectionScope.LocalMachine) : b);
    }
    public string Load()
    {
        if (Open) return "";
        var b = File.ReadAllBytes(file);
        return Encoding.UTF8.GetString(OperatingSystem.IsWindows() ? ProtectedData.Unprotect(b, null, DataProtectionScope.LocalMachine) : b);
    }

    static HttpClient Client(string key, string accept)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SignTower");
        http.DefaultRequestHeaders.Accept.ParseAdd(accept);
        if (key != "") http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return http;
    }

    /// <summary>La dernière version publiée, ou rien si aucune ne l'est encore.</summary>
    public async Task<Edition?> Latest(string key, CancellationToken stop = default)
    {
        using var http = Client(key, "application/vnd.github+json");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop); limit.CancelAfter(TimeSpan.FromSeconds(20));
        using var r = await http.GetAsync($"{root}/repos/{Repository}/releases/latest", limit.Token);
        if (r.StatusCode == HttpStatusCode.Unauthorized) throw new KeyRefused("La clé GitHub a expiré ou n'est pas valable.");
        if (r.StatusCode == HttpStatusCode.NotFound)
        {
            if (Open) return null;
            // GitHub répond de la même façon sans accès et sans version : le dépôt lui-même fait la différence.
            using var repo = await http.GetAsync($"{root}/repos/{Repository}/contents/", limit.Token);
            if (repo.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden) throw new KeyRefused($"Cette clé ne donne pas accès au dépôt {Repository}. Vérifiez « Repository access » et la permission « Contents ».");
            repo.EnsureSuccessStatusCode(); return null;
        }
        r.EnsureSuccessStatusCode();
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(limit.Token));
        if (Open) return Version.TryParse(d.RootElement.GetProperty("tag_name").GetString()!.TrimStart('v'), out var tag) ? new(tag, "", "", 0) : null;
        var a = d.RootElement.GetProperty("assets").EnumerateArray().FirstOrDefault(x => x.GetProperty("name").GetString() is { } n && n.StartsWith("SignTower-Serveur") && n.EndsWith(".exe"));
        if (a.ValueKind != JsonValueKind.Object || !Version.TryParse(d.RootElement.GetProperty("tag_name").GetString()!.TrimStart('v'), out var v)) return null;
        return new(v, a.GetProperty("url").GetString()!, a.TryGetProperty("digest", out var g) && g.GetString() is { } s && s.StartsWith("sha256:") ? s[7..] : "", a.GetProperty("size").GetInt64());
    }

    public async Task Download(string key, Edition e, string target, Action<int> progress, CancellationToken stop = default)
    {
        if (e.Sha == "") throw new InvalidDataException("GitHub ne donne pas l'empreinte du fichier.");
        using var http = Client(key, "application/octet-stream");
        using var r = await http.GetAsync(e.Url, HttpCompletionOption.ResponseHeadersRead, stop);
        r.EnsureSuccessStatusCode();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); long done = 0;
        await using (var from = await r.Content.ReadAsStreamAsync(stop))
        await using (var to = File.Create(target))
        {
            var buffer = new byte[1 << 17]; int n;
            while ((n = await from.ReadAsync(buffer, stop)) > 0) { await to.WriteAsync(buffer.AsMemory(0, n), stop); hash.AppendData(buffer, 0, n); done += n; progress((int)Math.Min(100, done * 100 / Math.Max(e.Size, 1))); }
        }
        if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(e.Sha, StringComparison.OrdinalIgnoreCase)) { File.Delete(target); throw new InvalidDataException("le fichier reçu est incomplet ou modifié."); }
    }
}
