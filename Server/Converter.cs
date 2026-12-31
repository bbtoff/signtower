using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading.Channels;

/// <summary>Rend chaque fichier lisible par les écrans, un par un, en arrière-plan.</summary>
partial class Converter(Store store, string folder, string? configured, Decks decks, ILogger<Converter> log) : BackgroundService
{
    static readonly string[] Images = [".jpg", ".jpeg", ".png", ".gif", ".webp"];
    static readonly string[] OtherImages = [".bmp", ".tif", ".tiff", ".heic", ".heif", ".avif"];
    static readonly string[] Videos = [".mp4", ".webm", ".mov", ".m4v", ".avi", ".mkv", ".wmv", ".mpg", ".mpeg", ".flv", ".3gp", ".mts", ".m2ts", ".ts", ".ogv"];
    readonly Channel<string> queue = Channel.CreateUnbounded<string>();
    readonly ConcurrentDictionary<string, CancellationTokenSource> running = new();
    readonly string ffmpeg = configured ?? (OperatingSystem.IsWindows() ? Path.Combine(AppContext.BaseDirectory, "ffmpeg", "ffmpeg.exe") : "ffmpeg");

    public static string? KindOf(string ext) => ext == ".pdf" || Decks.Handles(ext) ? "pdf" : Images.Contains(ext) || OtherImages.Contains(ext) ? "image" : Videos.Contains(ext) ? "video" : null;
    public static string Mime(string file) => Path.GetExtension(file) switch
    {
        ".jpg" or ".jpeg" => "image/jpeg", ".png" => "image/png", ".gif" => "image/gif", ".webp" => "image/webp",
        ".mp4" => "video/mp4", ".webm" => "video/webm", _ => "application/octet-stream"
    };
    public bool Ready => !OperatingSystem.IsWindows() || File.Exists(ffmpeg);
    public void Enqueue(string id) => queue.Writer.TryWrite(id);
    public void Cancel(string id) { if (running.TryGetValue(id, out var c)) try { c.Cancel(); } catch (ObjectDisposedException) { } }

    /// <summary>Déclare prêt un fichier que les écrans savent déjà lire.</summary>
    public async Task Prepare(Media m, CancellationToken ct)
    {
        var ext = Path.GetExtension(m.Source!);
        var ready = Images.Contains(ext);
        if (ext is ".mp4" or ".webm")
            try { ready = (await Probe(Path.Combine(folder, m.Source!), ct)).Playable(ext); }
            catch (ConversionFailed) { /* le traitement en arrière-plan donnera l'erreur */ }
        if (!ready) return;
        var final = m.Id + ext;
        File.Move(Path.Combine(folder, m.Source!), Path.Combine(folder, final));
        m.Files = [final]; m.Source = null; m.Status = "ready";
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        // Conversions interrompues par un arrêt du serveur : elles reprennent du début.
        foreach (var id in store.Read(s => s.Media.Where(m => m.Status is "waiting" or "converting").Select(m => m.Id).Reverse().ToArray())) Enqueue(id);
        await foreach (var id in queue.Reader.ReadAllAsync(stop))
        {
            using var c = CancellationTokenSource.CreateLinkedTokenSource(stop);
            running[id] = c;
            try { await Convert(id, c.Token); }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { Clean(id); }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                log.LogError(e, "Conversion impossible : {Id}", id);
                var reason = e is ConversionFailed or PdfRefused ? e.Message : "La conversion a échoué. Vérifiez l'espace disque du serveur, puis réessayez.";
                store.Write(s => { if (s.Media.Find(m => m.Id == id) is { } m) { m.Status = "failed"; m.Error = reason; } });
            }
            finally { running.TryRemove(id, out _); }
        }
    }

    async Task Convert(string id, CancellationToken ct)
    {
        var job = store.Write(s =>
        {
            if (s.Media.Find(m => m.Id == id) is not { Status: "waiting" or "converting", Source: not null } m) return null;
            m.Status = "converting"; m.Progress = 0;
            return new { Source = Path.Combine(folder, m.Source), m.Kind };
        });
        if (job is null) return;
        string[] files;
        if (job.Kind == "pdf")
        {
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
#pragma warning disable CA1416 // vérifié juste au-dessus
            var work = Path.Combine(Path.GetTempPath(), "signtower-" + id);
            try
            {
                var pdf = Decks.Handles(Path.GetExtension(job.Source)) ? await decks.ToPdf(job.Source, work, ct) : job.Source;
                files = await Task.Run(() => Pdf.ToImages(pdf, folder, id, p => { ct.ThrowIfCancellationRequested(); Report(id, p); }), ct);
            }
            finally { try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch (IOException) { } }
        }
#pragma warning restore CA1416
        else if (job.Kind == "image")
        {
            files = [id + ".jpg"];
            await Run(["-i", job.Source, "-frames:v", "1", "-vf", "scale='min(3840,iw)':-2", "-q:v", "2", Path.Combine(folder, files[0])], null, ct);
            // Une photo d'iPhone (HEIC) est faite de tuiles. Mieux vaut un refus clair qu'un seul morceau affiché.
            var grid = GridLine().Match((await Start(["-i", job.Source], null, ct)).Text);
            using var made = SkiaSharp.SKCodec.Create(Path.Combine(folder, files[0]));
            if (made is null || grid.Success && (long)made.Info.Width * made.Info.Height < long.Parse(grid.Groups[1].Value) * long.Parse(grid.Groups[2].Value) / 2 && made.Info.Width < 3840)
                throw new ConversionFailed("Cette photo n'a pas pu être convertie. Enregistrez-la en JPG, puis réimportez-la.");
        }
        else
        {
            var info = await Probe(job.Source, ct);
            if (info.Video is null) throw new ConversionFailed("Ce fichier ne contient pas de vidéo lisible.");
            files = [id + ".mp4"];
            var target = Path.Combine(folder, files[0]);
            // Une vidéo H.264 dans un autre emballage (cas courant des MOV) se recopie sans perte, en quelques secondes.
            string[] video = info.Simple ? ["-c:v", "copy"]
                : ["-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-pix_fmt", "yuv420p", "-vf", "scale='min(3840,iw)':'min(3840,ih)':force_original_aspect_ratio=decrease:force_divisible_by=2"];
            string[] audio = info.Audio is null ? ["-an"] : info.Audio == "aac" ? ["-c:a", "copy"] : ["-c:a", "aac", "-b:a", "192k", "-ac", "2"];
            await Run(["-i", job.Source, "-map", "0:v:0", "-map", "0:a:0?", "-sn", "-dn", .. video, .. audio, "-movflags", "+faststart", target],
                info.Seconds > 0 ? done => Report(id, (int)(done / info.Seconds * 100)) : null, ct);
        }
        var size = files.Sum(f => new FileInfo(Path.Combine(folder, f)).Length);
        string[] unused = [];
        var kept = store.Write(s =>
        {
            if (s.Media.Find(m => m.Id == id) is not { } m) return false;
            m.Files = files; m.Size = size; m.Source = null; m.Status = "ready"; m.Progress = 100;
            unused = s.Settle(m);
            return true;
        });
        if (kept) Remove([Path.GetFileName(job.Source), .. unused]); else Clean(id);
    }

    public void Remove(IEnumerable<string> files)
    {
        foreach (var f in files) try { File.Delete(Path.Combine(folder, f)); } catch (IOException) { /* encore lu par un écran */ }
    }

    void Report(string id, int percent) => store.Touch(s =>
    {
        if (s.Media.Find(m => m.Id == id) is { } m) m.Progress = Math.Clamp(percent, 0, 99);
        return true;
    });

    void Clean(string id)
    {
        foreach (var f in Directory.GetFiles(folder, id + "*")) try { File.Delete(f); } catch (IOException) { }
    }

    record Info(string? Video, string? Audio, bool Yuv420, double Seconds)
    {
        public bool Simple => Video == "h264" && Yuv420;
        public bool Playable(string ext) => ext == ".webm" ? Video is "vp8" or "vp9" or "av1" : Simple && (Audio is null or "aac" or "mp3");
    }

    async Task<Info> Probe(string file, CancellationToken ct)
    {
        var (_, text) = await Start(["-i", file], null, ct); // sans sortie demandée, ffmpeg décrit le fichier et s'arrête
        var v = VideoLine().Match(text);
        var a = AudioLine().Match(text);
        var d = DurationLine().Match(text);
        return new(v.Success ? v.Groups[1].Value : null, a.Success ? a.Groups[1].Value : null, v.Value.Contains("yuv420p") && !v.Value.Contains("yuv420p10"),
            d.Success ? int.Parse(d.Groups[1].Value) * 3600 + int.Parse(d.Groups[2].Value) * 60 + double.Parse(d.Groups[3].Value, CultureInfo.InvariantCulture) : 0);
    }

    async Task Run(string[] args, Action<double>? progress, CancellationToken ct)
    {
        var (code, text) = await Start(["-y", "-progress", "pipe:1", .. args], progress, ct);
        if (code == 0) return;
        log.LogWarning("ffmpeg ({Code}) : {Text}", code, text[^Math.Min(text.Length, 1500)..]);
        throw new ConversionFailed("Ce fichier est abîmé ou son format n'est pas reconnu.");
    }

    async Task<(int Code, string Text)> Start(string[] args, Action<double>? progress, CancellationToken ct)
    {
        var info = new ProcessStartInfo(ffmpeg) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        // Seuls les fichiers locaux sont lus : une vidéo piégée ne peut pas faire appeler le réseau.
        foreach (var a in (string[])["-hide_banner", "-nostdin", "-protocol_whitelist", "file,pipe", .. args]) info.ArgumentList.Add(a);
        Process p;
        try { p = Process.Start(info)!; }
        catch (System.ComponentModel.Win32Exception) { throw new ConversionFailed("L'outil de conversion est absent du serveur (dossier ffmpeg)."); }
        using (p)
        {
            try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            using var kill = ct.Register(() => { try { p.Kill(true); } catch (InvalidOperationException) { } });
            var errors = p.StandardError.ReadToEndAsync(CancellationToken.None);
            while (await p.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
                if (line.StartsWith("out_time_us=") && long.TryParse(line.AsSpan(12), out var us)) progress?.Invoke(us / 1e6);
            var text = await errors;
            await p.WaitForExitAsync(CancellationToken.None);
            ct.ThrowIfCancellationRequested();
            return (p.ExitCode, text);
        }
    }

    [GeneratedRegex(@"Stream #0.*?: Video: (\w+).*")] private static partial Regex VideoLine();
    [GeneratedRegex(@"Stream #0.*?: Audio: (\w+)")] private static partial Regex AudioLine();
    [GeneratedRegex(@"Tile Grid.*?(\d{2,5})x(\d{2,5})")] private static partial Regex GridLine();
    [GeneratedRegex(@"Duration: (\d+):(\d+):([\d.]+)")] private static partial Regex DurationLine();
}

class ConversionFailed(string message) : Exception(message);
