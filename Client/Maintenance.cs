using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using Microsoft.Win32;

namespace SignTower.Client;

/// <summary>Échange entre l'affichage, sans droits d'administrateur, et le service qui installe les mises à jour.</summary>
static class Handover
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SignTower Client Maj");
    /// <summary>Dossier où l'affichage dépose sa demande : l'adresse de son serveur, rien d'autre.</summary>
    static readonly string Wishes = Path.Combine(Root, "demandes");
    static readonly string Status = Path.Combine(Root, "etat.txt");

    /// <summary>Vide si le service n'est pas installé ou ne tourne pas.</summary>
    public static string State()
    {
        try { return DateTime.UtcNow - File.GetLastWriteTimeUtc(Status) < TimeSpan.FromMinutes(3) ? File.ReadAllText(Status).Trim() : ""; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }
    public static void Tell(string text) { try { File.WriteAllText(Status, text); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    public static void Ask(string kind, string server)
    {
        try { if (Directory.Exists(Wishes)) File.WriteAllText(Path.Combine(Wishes, kind), server); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    public static string? Take(string kind)
    {
        var path = Path.Combine(Wishes, kind);
        try
        {
            var f = new FileInfo(path); if (!f.Exists) return null;
            var text = f.Length < 300 && f.LinkTarget is null ? File.ReadAllText(path).Trim() : ""; f.Delete();
            return Uri.TryCreate(text, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u.GetLeftPart(UriPartial.Authority) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}

/// <summary>
/// Service Windows « SignTower Client, mises à jour ». Il ne fait rien d'autre que remplacer le client, sur demande de la page Écrans.
/// Le PC retient la clé publique de son serveur à la première connexion : tout installateur qui n'est pas signé par elle est refusé.
/// </summary>
class Maintenance : ServiceBase
{
    const string Settings = @"SOFTWARE\SignTower\Client";
    readonly CancellationTokenSource stop = new();
    readonly HttpClient http = new(new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(8) }) { Timeout = TimeSpan.FromMinutes(20) };
    string state = "pret";
    public Maintenance() => ServiceName = "SignTowerClientMaj";
    protected override void OnStart(string[] args) => _ = Work();
    protected override void OnStop() => stop.Cancel();

    public async Task Work()
    {
        Directory.CreateDirectory(Path.Combine(Handover.Root, "demandes"));
        try { Reopen(); } catch (Exception e) { state = "erreur " + DateTime.Now.ToString("HH:mm") + " : la mise à jour est faite, mais l'affichage ne s'est pas rouvert (" + e.Message + ")"; }
        while (!stop.IsCancellationRequested)
        {
            try
            {
                Handover.Tell(state);
                if (Handover.Take("connexion") is { } s && Pinned() is null) await Pin(s);
                if (Handover.Take("mise-a-jour") is { } from) { state = "en cours"; Handover.Tell(state); await Update(from); state = "pret"; }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e) { state = "erreur " + DateTime.Now.ToString("HH:mm") + " : " + (e is HttpRequestException or TaskCanceledException ? "le serveur n'a pas envoyé la mise à jour" : e.Message.TrimEnd('.')); }
            try { await Task.Delay(3000, stop.Token); } catch (OperationCanceledException) { return; }
        }
    }

    static byte[]? Pinned() { using var k = Registry.LocalMachine.OpenSubKey(Settings); return k?.GetValue("CleServeur") is string s ? Convert.FromBase64String(s) : null; }
    async Task Pin(string server)
    {
        var key = Convert.FromBase64String(await http.GetStringAsync(server + "/client/cle", stop.Token));
        using (var test = RSA.Create()) test.ImportSubjectPublicKeyInfo(key, out _);
        using var k = Registry.LocalMachine.CreateSubKey(Settings); k.SetValue("CleServeur", Convert.ToBase64String(key));
    }

    record Manifest(string Version, string Sha, long Size, string Signature);
    async Task Update(string server)
    {
        if (Pinned() is null) await Pin(server);
        var m = await http.GetFromJsonAsync<Manifest>(server + "/client/version", stop.Token) ?? throw new InvalidDataException("réponse vide");
        using (var key = RSA.Create())
        {
            key.ImportSubjectPublicKeyInfo(Pinned()!, out _);
            if (!key.VerifyData(Encoding.UTF8.GetBytes($"SignTower Client\n{m.Version}\n{m.Sha}\n{m.Size}"), Convert.FromBase64String(m.Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
                throw new InvalidDataException("ce PC a été connecté à un autre serveur. Réinstallez le client à la main pour changer de serveur");
        }
        if (!Version.TryParse(m.Version, out var v) || v <= new Version(typeof(Maintenance).Assembly.GetName().Version!.ToString(3))) return;
        if (m.Size is <= 0 or > 1_000_000_000) throw new InvalidDataException("taille inattendue");
        var folder = Path.Combine(Handover.Root, "paquet"); // réservé aux administrateurs, comme son parent
        if (Directory.Exists(folder)) Directory.Delete(folder, true); Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "SignTower-Client.exe");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using (var r = await http.GetAsync(server + "/client", HttpCompletionOption.ResponseHeadersRead, stop.Token))
        {
            r.EnsureSuccessStatusCode();
            await using var from = await r.Content.ReadAsStreamAsync(stop.Token); await using var to = File.Create(file);
            var buffer = new byte[1 << 17]; long done = 0; int n;
            while ((n = await from.ReadAsync(buffer, stop.Token)) > 0)
            {
                if ((done += n) > m.Size) throw new InvalidDataException("fichier plus grand que prévu");
                hash.AppendData(buffer, 0, n); await to.WriteAsync(buffer.AsMemory(0, n), stop.Token);
                if (done * 100 / m.Size / 5 != (done - n) * 100 / m.Size / 5) Handover.Tell(state = $"en cours : {done * 100 / m.Size} %");
            }
        }
        if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(m.Sha, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("le fichier reçu est abîmé. Réessayez");
        Handover.Tell(state = "en cours : installation");
        // L'installateur arrête ce service, remplace les fichiers, puis le relance : il rouvre alors l'affichage.
        using var p = Process.Start(new ProcessStartInfo(file, "/S /MAJ") { UseShellExecute = false })!;
        await p.WaitForExitAsync(stop.Token);
        throw new InvalidOperationException("l'installateur s'est arrêté (code " + p.ExitCode + ")");
    }

    /// <summary>Après une mise à jour, rouvre l'affichage dans la session de la personne connectée.</summary>
    static void Reopen()
    {
        using var k = Registry.LocalMachine.OpenSubKey(Settings, true);
        if (k?.GetValue("Rouvrir") is null) return;
        k.DeleteValue("Rouvrir");
        if (Sessions.All().Where(s => s.User != "").OrderByDescending(s => s.Id == Sessions.Console).FirstOrDefault() is { } session) Sessions.StartAsUser(session.Id, Environment.ProcessPath!, "");
    }
}
