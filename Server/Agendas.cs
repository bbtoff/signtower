using System.Collections.Concurrent;
using System.Text.Json;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;

/// <summary>Un évènement, en millisecondes depuis 1970. La fin d'une journée entière est minuit, le lendemain.</summary>
record AgendaEvent(long Start, long End, bool AllDay, string Title, string Place);
record AgendaCopy(DateTimeOffset At, AgendaEvent[] Events);

/// <summary>
/// Lit des agendas Google par leur adresse iCal. C'est toujours le serveur qui appelle Google : rien n'est ouvert vers internet.
/// L'adresse secrète donne accès à tout l'agenda : elle ne sort jamais du serveur, ni vers la page de gestion, ni vers les écrans, ni dans le journal.
/// </summary>
class Agendas(Store store, string file, IConfiguration config, ILogger<Agendas> log) : BackgroundService
{
    const int MaxBytes = 20 * 1024 * 1024, Days = 45;
    static readonly TimeSpan Every = TimeSpan.FromMinutes(10), Again = TimeSpan.FromMinutes(2);
    readonly string root = config["AgendaUrl"] ?? "https://calendar.google.com";
    readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MaxBytes };
    readonly ConcurrentDictionary<string, AgendaCopy> known = Load(file);
    readonly ConcurrentDictionary<string, DateTimeOffset> tried = new();
    readonly ConcurrentDictionary<string, string> errors = new();

    public AgendaEvent[]? Get(string? id) => id is not null && known.TryGetValue(id, out var c) ? c.Events : null;
    public string? Error(string id) => errors.GetValueOrDefault(id);
    public DateTimeOffset? At(string id) => known.TryGetValue(id, out var c) ? c.At : null;

    /// <summary>Rend le chemin de l'adresse, ou une explication si ce n'est pas une adresse iCal de Google Agenda.</summary>
    public static (string? Path, string? Error) Check(string? address)
    {
        var a = address?.Trim() ?? "";
        if (a.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) a = "https://" + a[9..];
        if (!Uri.TryCreate(a, UriKind.Absolute, out var u) || u.Scheme != "https" || u.Host != "calendar.google.com" || !u.IsDefaultPort || u.UserInfo != "")
            return (null, "Collez l'adresse iCal d'un agenda Google. Elle commence par https://calendar.google.com/calendar/ical/.");
        if (!u.AbsolutePath.StartsWith("/calendar/ical/") || !u.AbsolutePath.EndsWith(".ics") || a.Length > 600)
            return (null, "Ce lien ouvre l'agenda, mais n'est pas son adresse iCal. Prenez l'« Adresse secrète au format iCal » dans les paramètres de l'agenda.");
        return (u.AbsolutePath, null);
    }

    /// <summary>Lit un agenda tout de suite. Rend une erreur lisible, ou null.</summary>
    public async Task<string?> Refresh(string id, string path, CancellationToken ct)
    {
        tried[id] = DateTimeOffset.UtcNow;
        try
        {
            using var r = await http.GetAsync(root + path, ct);
            if (r.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized)
                return errors[id] = "Google refuse cette adresse. Elle a pu être réinitialisée, ou l'agenda n'est pas public si c'est l'adresse publique.";
            if (!r.IsSuccessStatusCode) return errors[id] = "Google ne répond pas correctement pour l'instant (code " + (int)r.StatusCode + ").";
            var text = await r.Content.ReadAsStringAsync(ct);
            known[id] = new(DateTimeOffset.UtcNow, await Task.Run(() => Parse(text, DateTime.Today), ct));
            errors.TryRemove(id, out _);
            Save();
            return null;
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or OperationCanceledException or IOException)
        {
            log.LogWarning("Agenda injoignable : {Raison}", e.GetType().Name); // le message pourrait contenir l'adresse
            return errors[id] = "Google Agenda ne répond pas. Vérifiez l'accès du serveur à internet.";
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning("Agenda illisible : {Raison}", e.GetType().Name);
            return errors[id] = "Cet agenda n'a pas pu être lu.";
        }
    }

    public void Forget(string id) { known.TryRemove(id, out _); errors.TryRemove(id, out _); tried.TryRemove(id, out _); Save(); }
    void Save() { lock (known) File.WriteAllText(file, JsonSerializer.Serialize(known)); }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        do
        {
            foreach (var a in store.Read(s => s.Agendas.ToArray()))
            {
                var now = DateTimeOffset.UtcNow;
                if (tried.TryGetValue(a.Id, out var t) && now - t < (errors.ContainsKey(a.Id) ? Again : Every)) continue;
                try { await Refresh(a.Id, a.Path, stop); } catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    /// <summary>Évènements d'aujourd'hui aux prochaines semaines, répétitions, exceptions et fuseaux horaires compris.</summary>
    public static AgendaEvent[] Parse(string text, DateTime today)
    {
        var calendar = Ical.Net.Calendar.Load(text) ?? throw new FormatException();
        var until = today.AddDays(Days);
        var list = new List<AgendaEvent>();
        // Un évènement long a pu commencer avant : on remonte d'un mois.
        foreach (var o in calendar.GetOccurrences<CalendarEvent>(new CalDateTime(today.AddDays(-31).ToUniversalTime(), "UTC")))
        {
            if (o.Source is not CalendarEvent e) continue;
            var start = Local(o.Period.StartTime);
            if (start >= until) break;
            var allDay = !o.Period.StartTime.HasTime;
            var end = o.Period.EffectiveEndTime is { } x ? Local(x) : allDay ? start.AddDays(1) : start;
            if (end <= today && !(end == start && start >= today) || string.Equals(e.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase)) continue;
            list.Add(new(Ms(start), Ms(end), allDay, Short(e.Summary, 200) is { Length: > 0 } s ? s : "Occupé", Short(e.Location, 200)));
            if (list.Count == 400) break;
        }
        return [.. list.OrderBy(e => e.Start).ThenByDescending(e => e.AllDay).ThenBy(e => e.Title, StringComparer.CurrentCulture)];

        static DateTime Local(CalDateTime d) => d.HasTime ? d.IsFloating ? d.Value : d.AsUtc.ToLocalTime() : d.Value.Date;
        static long Ms(DateTime d) => new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Local)).ToUnixTimeMilliseconds();
        static string Short(string? v, int max) { v = v?.ReplaceLineEndings(" ").Trim() ?? ""; return v.Length > max ? v[..max] : v; }
    }

    static ConcurrentDictionary<string, AgendaCopy> Load(string file)
    {
        try { return JsonSerializer.Deserialize<ConcurrentDictionary<string, AgendaCopy>>(File.ReadAllText(file)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { return new(); }
    }
}
