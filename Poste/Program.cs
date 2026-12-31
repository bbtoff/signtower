using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;

namespace SignTower.Poste;

static class Program
{
    public static readonly string Version = typeof(Program).Assembly.GetName().Version!.ToString(3);
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SignTower Poste");

    [STAThread]
    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { Log.Add(args.FirstOrDefault() == "--bureau" ? Path.GetTempPath() : Folder, "Arrêt imprévu : " + e.ExceptionObject); if (args.FirstOrDefault() == "--bureau") Environment.Exit(3); };
        switch (args.FirstOrDefault())
        {
            case "--bureau" when args.Length == 2: // ouvert par le service, dans la session à servir
                // Jamais de boîte d'erreur : devant l'écran de connexion, elle serait une porte ouverte.
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                ApplicationConfiguration.Initialize();
                Application.Run(new Desk(args[1]));
                return 0;
            case "--configurer" when args.Length == 3:
                try { Config.Create(Folder, args[1], args[2]).Save(Folder); return 0; }
                catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException or CryptographicException) { return 2; }
            case "--essai" when args.Length >= 3: // sans service, dans la session ouverte : --essai <serveur> <clé> [libre]
                var folder = Path.Combine(Path.GetTempPath(), "SignTower Poste essai");
                var config = Config.Create(folder, args[1], args[2]); config.Save(folder);
                using (var agent = new Agent(config, folder, new TrialDesktops(args.Contains("libre")))) agent.Run(CancellationToken.None).Wait();
                return 0;
            default:
                ServiceBase.Run(new PosteService());
                return 0;
        }
    }
}

class PosteService : ServiceBase
{
    readonly CancellationTokenSource stop = new();
    Task work = Task.CompletedTask;
    public PosteService() { ServiceName = "SignTowerPoste"; CanShutdown = true; }
    protected override void OnStart(string[] args) => work = Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
            try
            {
                if (Config.Load(Program.Folder) is { } c) { using var agent = new Agent(c, Program.Folder, new WindowsDesktops()); await agent.Run(stop.Token); }
                else { Log.Add(Program.Folder, "Aucune configuration : relancez l'installateur avec /SERVEUR et /CLE."); await Task.Delay(TimeSpan.FromMinutes(10), stop.Token); }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Log.Add(Program.Folder, "Erreur : " + e); await Task.Delay(30_000); }
    });
    protected override void OnStop() { stop.Cancel(); work.Wait(8000); }
    protected override void OnShutdown() => OnStop();
}

/// <summary>Adresse du serveur et clé propre à ce PC. La clé d'installation, commune à tous, n'est pas gardée.</summary>
record Config(string Server, string Id, string Secret)
{
    static string PathOf(string folder) => Path.Combine(folder, "poste.bin");

    public static Config? Load(string folder)
    {
        try { return JsonSerializer.Deserialize<Config>(ProtectedData.Unprotect(File.ReadAllBytes(PathOf(folder)), null, DataProtectionScope.LocalMachine)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { return null; }
    }
    public void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(PathOf(folder), ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(this), null, DataProtectionScope.LocalMachine));
    }
    public static Config Create(string folder, string server, string key)
    {
        key = key.Trim().ToUpperInvariant();
        if (key.Length != 40 || !key.All(char.IsAsciiHexDigit)) throw new FormatException("Clé non valable.");
        var t = server.Trim(); var full = t.Contains("://");
        if (!Uri.TryCreate(full ? t : "http://" + t, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || u.Host == "") throw new FormatException("Adresse non valable.");
        var root = !full && u.IsDefaultPort && !t.Contains(":80") ? $"http://{u.Host}:8085" : u.GetLeftPart(UriPartial.Authority);
        var id = Load(folder)?.Id ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(16)); // une réinstallation garde la même identité
        return new(root, id, Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes("SignTower PC 1\n" + id))));
    }
}

static class Log
{
    static readonly Lock Gate = new();
    public static void Add(string folder, string line)
    {
        lock (Gate)
            try
            {
                var path = Path.Combine(folder, folder == Path.GetTempPath() ? "SignTower-Poste.txt" : "journal.txt");
                if (File.Exists(path) && new FileInfo(path).Length > 500_000) File.Move(path, path + ".ancien", true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

// ---------- Échanges, avec le serveur puis avec le bureau ----------
record AlertEnd(string Title, string Text, string Color);
record AlertInfo(string Id, string Title, string Text, string Color, bool Exercise, AlertEnd? End, bool Info = false, string? Style = null, DateTimeOffset? Until = null);
record VideoFile(string File, string Sha, long Size);
record TrailerInfo(string Id, string Title, string Info, string File);
record Orders(AlertInfo? Alert, VideoFile[]? Files, TrailerInfo[]? Trailers, int Idle, bool Sound, bool Invite);

/// <summary>Ce que le service demande au bureau d'une session.</summary>
record DeskOrders(AlertInfo? Alert, TrailerInfo[] Trailers, bool Free, int Idle, bool Sound, bool Lost);
/// <summary>Ce que le bureau raconte au service. Kind : shown, read, end, play, view, playing, problem.</summary>
record DeskEvent(string Kind, string? Value);
