using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace SignTower.Poste;

/// <summary>Une session où afficher. Free : personne n'est connecté.</summary>
record Spot(string Key, int Session, bool Login, bool Free);

interface IDesktops
{
    /// <summary>Bureaux disponibles : celui de chaque personne connectée, et l'écran de connexion.</summary>
    List<Spot> Spots();
    int Open(Spot spot, string pipe);
    SecurityIdentifier? Reader(Spot spot);
}

class WindowsDesktops : IDesktops
{
    public List<Spot> Spots()
    {
        var list = new List<Spot>();
        foreach (var s in Sessions.All())
        {
            if (s.User != "" && s.Active) list.Add(new($"{s.Id}/{s.User}", s.Id, false, false));
            // L'écran de connexion sert aussi d'écran de verrouillage : une alerte doit s'y voir.
            list.Add(new($"{s.Id}/connexion", s.Id, true, s.User == "" && s.Id == Sessions.Console));
        }
        return list;
    }
    public int Open(Spot s, string pipe) => s.Login ? Sessions.StartOnLogin(s.Session, Environment.ProcessPath!, "--bureau " + pipe) : Sessions.StartAsUser(s.Session, Environment.ProcessPath!, "--bureau " + pipe);
    public SecurityIdentifier? Reader(Spot s) => s.Login ? null : Sessions.Sid(s.Session);
}

/// <summary>Essai dans la session ouverte, sans service.</summary>
class TrialDesktops(bool free) : IDesktops
{
    public List<Spot> Spots() => [new("essai", 0, free, free)];
    public int Open(Spot s, string pipe) => Process.Start(Environment.ProcessPath!, "--bureau " + pipe).Id;
    public SecurityIdentifier? Reader(Spot s) => null;
}

/// <summary>Suit les consignes du serveur, copie les vidéos à l'avance et ouvre ce qu'il faut sur chaque bureau.</summary>
sealed class Agent : IDisposable
{
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    readonly Config config; readonly string folder, videos; readonly IDesktops desktops; readonly byte[] secret;
    readonly HttpClient http = new(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(8) }) { Timeout = Timeout.InfiniteTimeSpan };
    readonly Dictionary<string, Desktop> open = []; readonly Dictionary<string, DateTime> retry = [];
    readonly ConcurrentDictionary<string, int> plays = new(), views = new();
    readonly SemaphoreSlim changed = new(0); // réveille l'affichage
    volatile Orders orders = new(null, null, null, 3, false, false);
    string seen = "", shown = "", read = "", ended = ""; string? playing, problem;
    CancellationTokenSource wait = new(); DateTime lastAnswer = DateTime.UtcNow; bool refused;
    TimeSpan skew; // heure du serveur moins celle du PC, qui n'est pas toujours à l'heure

    public Agent(Config config, string folder, IDesktops desktops)
    {
        (this.config, this.folder, this.desktops, secret) = (config, folder, desktops, Convert.FromHexString(config.Secret));
        videos = Directory.CreateDirectory(Path.Combine(folder, "videos")).FullName;
    }

    public async Task Run(CancellationToken stop)
    {
        Log.Add(folder, $"SignTower Poste {Program.Version}, serveur {config.Server}");
        using var all = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var tasks = new[] { Talk(all.Token), Show(all.Token), Copy(all.Token) };
        await Task.WhenAny(tasks); all.Cancel();
        try { await Task.WhenAll(tasks); } catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally { foreach (var d in open.Values) d.Dispose(); }
    }

    // ---------- Serveur ----------
    HttpRequestMessage Signed(HttpMethod method, string path, byte[] body, out string nonce)
    {
        nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var r = new HttpRequestMessage(method, config.Server + path) { Content = method == HttpMethod.Post ? new ByteArrayContent(body) : null };
        r.Headers.Add("X-Poste", config.Id); r.Headers.Add("X-Nonce", nonce); r.Headers.Add("X-Signature", Sign("demande", path, nonce, Sha(body)));
        return r;
    }
    string Sign(params string[] parts) => Convert.ToHexString(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(string.Join('\n', parts))));
    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));

    async Task Talk(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var fresh = new CancellationTokenSource(); wait = fresh;
            var (sentPlays, sentViews) = (plays.ToDictionary(), views.ToDictionary());
            var alert = orders.Alert?.Id;
            var body = JsonSerializer.SerializeToUtf8Bytes(new { name = Environment.MachineName, version = Program.Version, activity = playing is not null ? "playing" : desktops.Spots().Any(s => !s.Login) ? "busy" : "free", playing, problem,
                files = Directory.GetFiles(videos, "*.mp4").Select(Path.GetFileName), alertId = alert, shown = alert is not null && shown == alert, read = alert is not null && read == alert, endShown = alert is not null && ended == alert, seen, plays = sentPlays, views = sentViews }, Web);
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop, fresh.Token); limit.CancelAfter(TimeSpan.FromSeconds(40));
                using var ask = Signed(HttpMethod.Post, "/api/poste/sync", body, out var nonce);
                using var r = await http.SendAsync(ask, limit.Token);
                if (r.StatusCode == HttpStatusCode.Unauthorized)
                {
                    if (!refused) Log.Add(folder, "Le serveur ne reconnaît pas ce PC : fonction désactivée, ou clé renouvelée."); refused = true;
                    // Refus non signé : il ne peut venir que d'un serveur désactivé ou d'un imposteur. Rien n'est effacé pendant une alerte.
                    await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(45, 75)), stop); continue;
                }
                r.EnsureSuccessStatusCode();
                var answer = await r.Content.ReadAsByteArrayAsync(limit.Token); var sum = Sha(answer);
                var sign = r.Headers.TryGetValues("X-Signature", out var h) ? h.First() : "";
                if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign("réponse", nonce, sum)), Encoding.UTF8.GetBytes(sign))) throw new HttpRequestException("Réponse non signée par le serveur SignTower : ignorée.");
                foreach (var (k, n) in sentPlays) plays.AddOrUpdate(k, 0, (_, v) => v - n); foreach (var (k, n) in sentViews) views.AddOrUpdate(k, 0, (_, v) => v - n);
                foreach (var k in plays.Where(x => x.Value == 0)) plays.TryRemove(k); foreach (var k in views.Where(x => x.Value == 0)) views.TryRemove(k);
                if (refused || !Linked) Log.Add(folder, "Serveur joint."); refused = false; lastAnswer = DateTime.UtcNow;
                if (r.Headers.TryGetValues("X-SignTower-Now", out var n0) && long.TryParse(n0.First(), out var ms) && TimeSpan.FromMilliseconds(ms - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) is var gap && (gap - skew).Duration() > TimeSpan.FromSeconds(1)) skew = gap;
                if (sum != seen) { orders = JsonSerializer.Deserialize<Orders>(answer, Web)!; seen = sum; }
                changed.Release();
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) when (fresh.IsCancellationRequested) { await Task.Delay(150, stop); } // une nouvelle à donner tout de suite
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException)
            {
                if (Linked && e is HttpRequestException) Log.Add(folder, "Serveur injoignable : " + e.Message);
                await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(4, 10)), stop); // les PC ne reviennent pas tous à la même seconde
            }
        }
    }
    bool Linked => DateTime.UtcNow - lastAnswer < TimeSpan.FromSeconds(60);

    async Task Copy(CancellationToken stop)
    {
        while (true)
        {
            await Task.Delay(3000, stop);
            if (orders.Files is not { } files) continue;
            foreach (var f in Directory.GetFiles(videos)) if (files.All(w => w.File != Path.GetFileName(f))) try { File.Delete(f); } catch (IOException) { /* encore lu */ } catch (UnauthorizedAccessException) { }
            string? trouble = null;
            foreach (var w in files)
            {
                if (w.File.Length > 80 || !w.File.EndsWith(".mp4") || w.File.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                var path = Path.Combine(videos, w.File); if (File.Exists(path)) continue;
                try
                {
                    if (new DriveInfo(Path.GetPathRoot(videos)!).AvailableFreeSpace < w.Size + 3_000_000_000) { trouble = "Pas assez de place sur le disque pour les trailers."; continue; }
                    using var ask = Signed(HttpMethod.Get, "/api/poste/video/" + w.File, [], out _);
                    using var r = await http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stop);
                    if (r.StatusCode == HttpStatusCode.ServiceUnavailable) { await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(15, 60)), stop); break; } // chacun son tour
                    r.EnsureSuccessStatusCode();
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    await using (var from = await r.Content.ReadAsStreamAsync(stop)) await using (var to = File.Create(path + ".part"))
                    {
                        var buffer = new byte[1 << 17]; long total = 0;
                        while (true)
                        {
                            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(stop); quiet.CancelAfter(TimeSpan.FromSeconds(60));
                            var n = await from.ReadAsync(buffer, quiet.Token); if (n == 0) break;
                            if ((total += n) > w.Size + 1_000_000) throw new IOException("Fichier plus grand que prévu.");
                            hash.AppendData(buffer, 0, n); await to.WriteAsync(buffer.AsMemory(0, n), stop);
                        }
                    }
                    if (Convert.ToHexString(hash.GetHashAndReset()) != w.Sha) throw new IOException("Vidéo reçue abîmée : elle sera recopiée.");
                    File.Move(path + ".part", path, true); Log.Add(folder, "Vidéo copiée : " + w.File); changed.Release(); wait.Cancel();
                }
                catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException || e is OperationCanceledException && !stop.IsCancellationRequested)
                { trouble = "Copie d'une vidéo impossible : " + e.Message; Log.Add(folder, trouble); await Task.Delay(20_000, stop); }
            }
            if (trouble is not null || problem?.StartsWith("Lecture") != true) problem = trouble;
        }
    }

    // ---------- Bureaux ----------
    async Task Show(CancellationToken stop)
    {
        while (true)
        {
            await changed.WaitAsync(1500, stop); while (changed.CurrentCount > 0) await changed.WaitAsync(stop);
            var o = orders; var away = DateTime.UtcNow - lastAnswer;
            // La fin d'alerte n'intéresse que les PC qui ont montré l'alerte.
            var alert = o.Alert is { End: not null } a && shown != a.Id || o.Alert is { Info: true } && away > TimeSpan.FromMinutes(10) ? null : o.Alert; // un message global ne reste pas sans serveur
            if (alert is { Info: true, Until: { } until }) alert = until - skew <= DateTimeOffset.UtcNow ? null : alert with { Until = until - skew }; // retiré à l'heure annoncée, même sans serveur
            var list = away > TimeSpan.FromMinutes(10) || refused ? [] : (o.Trailers ?? []).Where(t => File.Exists(Path.Combine(videos, t.File))).Select(t => t with { File = Path.Combine(videos, t.File) }).ToArray();
            var spots = desktops.Spots(); var needed = new HashSet<string>();
            foreach (var s in spots)
            {
                var trailers = s.Free || !s.Login && o.Invite ? list : [];
                if (alert is null && trailers.Length == 0) continue;
                needed.Add(s.Key);
                if (open.TryGetValue(s.Key, out var d) && d.Closed) { d.Dispose(); open.Remove(s.Key); d = null; retry[s.Key] = DateTime.UtcNow.AddSeconds(alert is null ? 60 : 3); }
                if (d is null)
                {
                    if (retry.TryGetValue(s.Key, out var t) && DateTime.UtcNow < t) continue;
                    try { open[s.Key] = d = new Desktop(s, desktops, Heard); }
                    catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException) { Log.Add(folder, $"Ouverture impossible ({s.Key}) : {e.Message}"); problem = "Affichage impossible : " + e.Message; retry[s.Key] = DateTime.UtcNow.AddSeconds(alert is null ? 60 : 5); continue; }
                }
                d.Tell(new(alert, trailers, s.Free, Math.Clamp(o.Idle, 1, 120), o.Sound, alert is not null && !Linked));
            }
            foreach (var k in open.Keys.Where(k => !needed.Contains(k)).ToArray()) { open[k].Tell(new(null, [], false, 1, false, false)); open[k].Dispose(); open.Remove(k); }
            if (open.Count == 0 && playing is not null) { playing = null; wait.Cancel(); }
        }
    }

    void Heard(DeskEvent e)
    {
        switch (e.Kind)
        {
            case "shown": if (shown == e.Value) return; shown = e.Value ?? ""; break;
            case "read": if (read == e.Value) return; read = e.Value ?? ""; break;
            case "end": if (ended == e.Value) return; ended = e.Value ?? ""; break;
            case "play": if (orders.Trailers?.Any(t => t.Id == e.Value) == true) plays.AddOrUpdate(e.Value!, 1, (_, n) => n + 1); return;
            case "view": if (orders.Trailers?.Any(t => t.Id == e.Value) == true) views.AddOrUpdate(e.Value!, 1, (_, n) => n + 1); return;
            case "playing": playing = e.Value; if (e.Value is not null) problem = null; break;
            case "problem": problem = "Lecture impossible : " + e.Value; Log.Add(folder, problem); break;
            default: return;
        }
        wait.Cancel();
    }

    public void Dispose() { foreach (var d in open.Values) d.Dispose(); http.Dispose(); }
}

/// <summary>Programme ouvert sur un bureau, et le canal qui le relie au service. Il se ferme avec le canal.</summary>
sealed class Desktop : IDisposable
{
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    readonly NamedPipeServerStream pipe; readonly int pid; readonly Task ready; readonly DateTime born = DateTime.UtcNow;
    string last = ""; StreamWriter? writer; volatile bool closed;
    public bool Closed => closed || writer is null && DateTime.UtcNow - born > TimeSpan.FromSeconds(30);

    public Desktop(Spot spot, IDesktops desktops, Action<DeskEvent> heard)
    {
        // Canal à nom aléatoire, réservé à la personne de cette session et ouvert une seule fois.
        var name = "SignTower.Poste." + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var rights = new PipeSecurity(); rights.AddAccessRule(new(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        if (desktops.Reader(spot) is { } who) rights.AddAccessRule(new(who, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance | PipeAccessRights.Synchronize, AccessControlType.Allow));
        pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, rights);
        try { pid = desktops.Open(spot, name); } catch { pipe.Dispose(); throw; }
        ready = Listen(heard);
    }

    async Task Listen(Action<DeskEvent> heard)
    {
        try
        {
            await pipe.WaitForConnectionAsync();
            if (GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var from) && from != pid) { closed = true; return; }
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, true);
            lock (pipe) { writer = new(pipe, new UTF8Encoding(false), 1024, true) { AutoFlush = true }; if (last != "") writer.WriteLine(last); }
            while (await reader.ReadLineAsync() is { Length: < 2000 } line) if (JsonSerializer.Deserialize<DeskEvent>(line, Web) is { } e) heard(e);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or JsonException or InvalidOperationException) { }
        closed = true;
    }

    public void Tell(DeskOrders o)
    {
        var line = JsonSerializer.Serialize(o, Web);
        lock (pipe)
        {
            if (line == last) return; last = line;
            try { writer?.WriteLine(line); } catch (Exception e) when (e is IOException or ObjectDisposedException) { closed = true; }
        }
    }

    public void Dispose()
    {
        closed = true; try { pipe.Dispose(); } catch (IOException) { }
        _ = Task.Run(async () => { await Task.Delay(3000); try { using var p = Process.GetProcessById(pid); if (p.ProcessName == Process.GetCurrentProcess().ProcessName) p.Kill(); } catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException) { } });
    }
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out int pid);
}
