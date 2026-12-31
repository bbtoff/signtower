using System.Security.Cryptography;
using System.Text.Json;

/// <summary>Contenu préparé par une personne dont les envois attendent l'accord d'un administrateur. Rien n'en est affiché avant.</summary>
class Proposal
{
    public string Id { get; set; } = "";
    /// <summary>slot (programmation), layout (composition à publier) ou playlist (liste déjà affichée).</summary>
    public string Kind { get; set; } = "slot";
    public string AuthorId { get; set; } = "";
    public DateTimeOffset At { get; set; }
    /// <summary>Ce que la proposition modifie. Rien pour une nouvelle programmation.</summary>
    public string? TargetId { get; set; }
    public string Title { get; set; } = "";
    public Slot? Slot { get; set; }
    public Scene? Scene { get; set; }
    public string[] ScreenIds { get; set; } = [];
    public Playlist? Playlist { get; set; }
    /// <summary>Rien : en attente. Sinon refusée, avec la raison, parfois vide.</summary>
    public string? Refusal { get; set; }

    Scene? Shown(State s) => Scene ?? (Slot is { } p ? s.SceneOf(p) : null);

    /// <summary>Empreinte de tout ce que l'administrateur regarde : on n'accepte jamais autre chose.</summary>
    public string Mark(State s)
    {
        var lists = (Shown(s)?.Zones ?? []).Select(z => s.Playlists.Find(l => l.Id == z.PlaylistId)).OfType<Playlist>().Append(Playlist).OfType<Playlist>().ToArray();
        var media = lists.SelectMany(l => l.Items.Select(i => i.MediaId)).Concat((Shown(s)?.Zones ?? []).Select(z => z.MediaId)).Distinct()
            .Select(id => s.Media.Find(m => m.Id == id)).OfType<Media>().Select(m => new { m.Id, m.Files, coming = s.Media.Any(x => x.ReplacesId == m.Id) });
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Slot, ScreenIds, scene = Shown(s), lists, media })))[..24];
    }

    public object View(State s) => new
    {
        Id, Kind, AuthorId, author = s.Users.Find(u => u.Id == AuthorId)?.Login, At, TargetId, Title, Slot, scene = Shown(s), Playlist, Refusal, mark = Mark(s),
        screenIds = Slot?.ScreenIds ?? (Playlist is null ? ScreenIds : [.. s.Showing(x => x.Zones.Any(z => z.PlaylistId == TargetId)).Select(x => x.Id)])
    };
}

static class Shown
{
    /// <summary>Écrans où passe un contenu, en permanence ou par une programmation en cours ou à venir.</summary>
    public static IEnumerable<Screen> Showing(this State s, Func<Scene, bool> has)
    {
        var slots = s.Slots.Where(p => !p.Finished(DateTime.Now) && s.SceneOf(p) is { } x && has(x)).SelectMany(p => p.ScreenIds).ToHashSet();
        return s.Screens.Where(x => slots.Contains(x.Id) || s.Layouts.Find(l => l.Id == x.LayoutId)?.Published is { } p && has(p));
    }
    public static IEnumerable<Screen> Showing(this State s, Layout l) => s.Screens.Where(x => x.LayoutId == l.Id || s.Slots.Any(p => p.LayoutId == l.Id && p.ScreenIds.Contains(x.Id) && !p.Finished(DateTime.Now)));

    public static bool Shows(this Scene x, State s, string mediaId) => x.Zones.Any(z => z.MediaId == mediaId || s.Playlists.Find(p => p.Id == z.PlaylistId)?.Items.Any(i => i.MediaId == mediaId) == true);

    /// <summary>Un contenu partagé change partout à la fois : refusé s'il passe sur un écran que la personne ne gère pas.</summary>
    public static string? Frozen(this State s, User u, Func<Scene, bool> has, string what, bool asked = false)
    {
        var on = s.Showing(has).ToArray();
        if (on.Where(x => !u.Manages(x.Id)).Select(x => x.Login).ToArray() is { Length: > 0 } where) return $"{what} passe aussi sur {string.Join(", ", where)}, que vous ne gérez pas. Travaillez sur une copie.";
        return asked && u.Asks && on.Length > 0 ? $"{what} est déjà affiché. Seul un administrateur peut changer sa date de fin." : null;
    }

    public static Playlist Checked(this Playlist p, State s)
    {
        p.Items = (p.Items ?? []).Where(i => s.Media.Any(m => m.Id == i.MediaId)).Take(500).ToList();
        foreach (var i in p.Items) { i.Seconds = Math.Clamp(i.Seconds, 1, 3600); i.Pages = i.Pages is { Length: <= 200 } ? i.Pages.Trim() : ""; }
        return p;
    }
}
