using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SignTower.Client;

record Reply(byte[] Body, string Type, bool Offline);

/// <summary>
/// Copie locale de ce que l'écran diffuse : la page, la programmation des 7 prochains jours et les médias.
/// Si le serveur ne répond plus, l'affichage continue avec elle, même après un redémarrage du PC.
/// </summary>
sealed partial class Offline : IDisposable
{
    public const string Host = "medias.signtower.example"; // nom réservé, qui n'existe pas sur internet
    static readonly Dictionary<string, string> Pages = new()
    {
        ["/player.html"] = "text/html; charset=utf-8", ["/player.js"] = "text/javascript", ["/scene.js"] = "text/javascript", ["/widgets.js"] = "text/javascript",
        ["/util.js"] = "text/javascript", ["/style.css"] = "text/css", ["/signtower.webp"] = "image/webp", ["/signtower.svg"] = "image/svg+xml", ["/api/screen/scene"] = "application/json; charset=utf-8"
    };
    readonly string server, pages;
    readonly HttpClient quick = new() { Timeout = TimeSpan.FromSeconds(5) }, slow = new() { Timeout = Timeout.InfiniteTimeSpan };
    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim one = new(1, 1);
    public string Medias { get; }

    /// <summary>Dossier choisi à l'installation, ou celui de l'utilisateur s'il n'est pas utilisable.</summary>
    public static string Folder(string fallback)
    {
        if (OperatingSystem.IsWindows() && Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\SignTower\Client", "Medias", null) is string { Length: > 0 } chosen)
            try
            {
                var test = Path.Combine(Directory.CreateDirectory(chosen).FullName, "essai-" + Environment.ProcessId);
                File.WriteAllText(test, ""); File.Delete(test);
                return chosen;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return fallback;
    }

    public Offline(string folder, string server, string token)
    {
        this.server = server;
        var root = Path.Combine(folder, "Copie", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(server)))[..12]);
        pages = Directory.CreateDirectory(Path.Combine(root, "page")).FullName;
        Medias = Directory.CreateDirectory(Path.Combine(root, "medias")).FullName;
        foreach (var h in new[] { quick, slow }) h.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public static bool Handles(string path) => Pages.ContainsKey(path);

    /// <summary>La réponse du serveur, ou sa dernière copie s'il est injoignable. Rien si aucune copie n'existe.</summary>
    public async Task<Reply?> Get(string path)
    {
        var file = Path.Combine(pages, path.Trim('/').Replace('/', '-'));
        try
        {
            using var r = await quick.GetAsync(server + path, stop.Token);
            if (r.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return null; // le programme demandera une nouvelle connexion
            r.EnsureSuccessStatusCode();
            var body = await r.Content.ReadAsByteArrayAsync(stop.Token);
            var old = File.Exists(file) ? await File.ReadAllBytesAsync(file, stop.Token) : null;
            if (old is null || !old.SequenceEqual(body))
            {
                await File.WriteAllBytesAsync(file + ".tmp", body, stop.Token);
                File.Move(file + ".tmp", file, true);
            }
            return new(Local(path, body), Pages[path], false);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            try { return File.Exists(file) ? new(Local(path, File.ReadAllBytes(file)), Pages[path], true) : null; }
            catch (IOException) { return null; }
        }
    }

    /// <summary>Les médias déjà copiés sont lus sur le PC, et non plus sur le serveur.</summary>
    byte[] Local(string path, byte[] body) => path != "/api/screen/scene" ? body
        : Encoding.UTF8.GetBytes(MediaLink().Replace(Encoding.UTF8.GetString(body), m => File.Exists(Path.Combine(Medias, m.Groups[1].Value)) ? $"\"https://{Host}/{m.Groups[1].Value}\"" : m.Value));

    /// <summary>Copie les médias qui manquent et retire ceux qui ne servent plus.</summary>
    public async Task Sync()
    {
        if (!await one.WaitAsync(0)) return;
        try
        {
            var file = Path.Combine(pages, "api-screen-scene");
            if (!File.Exists(file)) return;
            var wanted = MediaLink().Matches(await File.ReadAllTextAsync(file, stop.Token)).Select(m => m.Groups[1].Value).Distinct().ToArray();
            foreach (var name in wanted)
            {
                var to = Path.Combine(Medias, name);
                if (File.Exists(to)) continue;
                using var r = await slow.GetAsync(server + "/media/" + name, HttpCompletionOption.ResponseHeadersRead, stop.Token);
                if (!r.IsSuccessStatusCode) continue;
                var size = r.Content.Headers.ContentLength ?? 0;
                if (new DriveInfo(Path.GetFullPath(Medias)).AvailableFreeSpace < size + 1_000_000_000) continue; // ce média restera lu sur le serveur
                await using (var from = await r.Content.ReadAsStreamAsync(stop.Token))
                await using (var part = File.Create(to + ".part"))
                {
                    var buffer = new byte[1 << 17];
                    while (true)
                    {
                        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token); limit.CancelAfter(TimeSpan.FromSeconds(30));
                        var n = await from.ReadAsync(buffer, limit.Token); if (n == 0) break;
                        await part.WriteAsync(buffer.AsMemory(0, n), stop.Token);
                    }
                    if (size > 0 && part.Length != size) throw new IOException("copie incomplète");
                }
                File.Move(to + ".part", to, true);
            }
            foreach (var old in Directory.GetFiles(Medias)) if (!wanted.Contains(Path.GetFileName(old))) try { File.Delete(old); } catch (IOException) { /* encore affiché */ }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException) { /* nouvel essai au prochain passage */ }
        finally { one.Release(); }
    }

    public void Dispose() { stop.Cancel(); quick.Dispose(); slow.Dispose(); }
    [GeneratedRegex(@"""/media/([0-9A-Za-z][0-9A-Za-z._-]*)""")] private static partial Regex MediaLink();
}
