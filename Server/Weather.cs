using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;

record Day(string Date, int Code, int Min, int Max);
record Forecast(DateTimeOffset At, int Temp, int Code, bool Daylight, Day[] Days, DateTimeOffset? Expires = null, DateTimeOffset? Modified = null);

/// <summary>
/// Seul endroit de SignTower qui appelle internet, et seulement si une composition contient la météo.
/// Service de l'institut météorologique norvégien (api.met.no), utilisable librement, y compris par une entreprise (CC BY 4.0).
/// Il reçoit les coordonnées arrondies de la ville et le contact choisi par l'administrateur, que ses conditions exigent.
/// </summary>
class Weather(Store store, string file, IConfiguration config, ILogger<Weather> log) : BackgroundService
{
    static readonly TimeSpan Every = TimeSpan.FromMinutes(20), TooOld = TimeSpan.FromHours(6);
    readonly string url = config["MeteoUrl"] ?? "https://api.met.no/weatherapi/locationforecast/2.0/compact";
    readonly HttpClient http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(10) };
    readonly ConcurrentDictionary<string, Forecast> known = Load(file);
    readonly ConcurrentDictionary<string, DateTimeOffset> tried = new();

    public static string Key(double lat, double lon) => string.Create(CultureInfo.InvariantCulture, $"{lat:0.00},{lon:0.00}");
    public Forecast? Get(string key) => known.TryGetValue(key, out var f) && DateTimeOffset.UtcNow - f.At < TooOld ? f : null;
    public Dictionary<string, Forecast> All() => known.Where(k => Get(k.Key) is not null).ToDictionary();

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        do
        {
            var (contact, places) = store.Read(s => (s.WeatherContact, s.Layouts.SelectMany(l => l.Scenes).SelectMany(c => c.Zones)
                .Where(z => z.Type == "weather" && z.City != "").Select(z => Key(z.Lat, z.Lon)).Distinct().ToArray()));
            if (contact is null) continue;
            foreach (var key in places)
            {
                var now = DateTimeOffset.UtcNow;
                if (known.TryGetValue(key, out var f) && (now - f.At < Every || now < f.Expires)) continue;
                if (tried.TryGetValue(key, out var t) && now - t < TimeSpan.FromMinutes(2)) continue;
                tried[key] = now;
                try
                {
                    known[key] = await Fetch(key, contact, f, stop);
                    foreach (var old in known.Keys.Except(places)) known.TryRemove(old, out _);
                    File.WriteAllText(file, JsonSerializer.Serialize(known));
                }
                catch (Exception e) when (e is HttpRequestException or JsonException or IOException or KeyNotFoundException or InvalidOperationException or FormatException
                    || e is OperationCanceledException && !stop.IsCancellationRequested)
                {
                    log.LogWarning("Météo indisponible : {Raison}", e.Message);
                }
            }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    async Task<Forecast> Fetch(string key, string contact, Forecast? old, CancellationToken ct)
    {
        var p = key.Split(',');
        using var q = new HttpRequestMessage(HttpMethod.Get, $"{url}?lat={p[0]}&lon={p[1]}");
        q.Headers.TryAddWithoutValidation("User-Agent", "SignTower/4 " + contact);
        q.Headers.IfModifiedSince = old?.Modified;
        using var r = await http.SendAsync(q, ct);
        if (r.StatusCode == HttpStatusCode.NotModified && old is not null) return old with { At = DateTimeOffset.UtcNow, Expires = r.Content.Headers.Expires };
        r.EnsureSuccessStatusCode();
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        return Parse(d.RootElement) with { Expires = r.Content.Headers.Expires, Modified = r.Content.Headers.LastModified };
    }

    static Forecast Parse(JsonElement root)
    {
        var now = DateTimeOffset.UtcNow;
        var steps = root.GetProperty("properties").GetProperty("timeseries").EnumerateArray().Select(e =>
        {
            var data = e.GetProperty("data");
            return (At: DateTimeOffset.Parse(e.GetProperty("time").GetString()!, CultureInfo.InvariantCulture).ToLocalTime(),
                Temp: data.GetProperty("instant").GetProperty("details").GetProperty("air_temperature").GetDouble(),
                Hour: Symbol(data, "next_1_hours"), Six: Symbol(data, "next_6_hours"));
        }).ToArray();
        var current = steps.LastOrDefault(s => s.At <= now, steps[0]);
        var symbol = current.Hour ?? current.Six ?? "cloudy";
        var days = steps.GroupBy(s => s.At.Date).Where(g => g.Count() >= 3).Take(6).Select(g =>
        {
            var noon = g.Where(s => (s.Six ?? s.Hour) is not null).OrderBy(s => Math.Abs((s.At.TimeOfDay - TimeSpan.FromHours(11)).TotalHours)).FirstOrDefault();
            return new Day(g.Key.ToString("yyyy-MM-dd"), Code(noon.Six ?? noon.Hour ?? "cloudy"), Round(g.Min(s => s.Temp)), Round(g.Max(s => s.Temp)));
        }).ToArray();
        return new(now, Round(current.Temp), Code(symbol), !symbol.EndsWith("_night"), days);

        static string? Symbol(JsonElement data, string period) => data.TryGetProperty(period, out var n) && n.TryGetProperty("summary", out var s) ? s.GetProperty("symbol_code").GetString() : null;
        static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
    }

    /// <summary>Traduit les symboles de met.no dans les codes que la page sait dessiner.</summary>
    static int Code(string symbol) => symbol.Split('_')[0] switch
    {
        "clearsky" => 0, "fair" => 1, "partlycloudy" => 2, "cloudy" => 3, "fog" => 45,
        var s when s.Contains("thunder") => 95,
        var s when s.Contains("sleet") => 68,
        var s when s.Contains("snowshowers") => 85,
        var s when s.Contains("snow") => 73,
        var s when s.Contains("showers") => 80,
        _ => 63
    };

    static ConcurrentDictionary<string, Forecast> Load(string file)
    {
        try { return JsonSerializer.Deserialize<ConcurrentDictionary<string, Forecast>>(File.ReadAllText(file)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException) { return new(); }
    }
}
