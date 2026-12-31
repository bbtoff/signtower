using System.Text;

/// <summary>PC annoncé par une liste (CSV ou annuaire), installé ou non.</summary>
class KnownPc
{
    public string Name { get; set; } = "";
    public string? PlaceId { get; set; }
    /// <summary>Lieu choisi ensuite dans la page : un nouvel import ne le change plus.</summary>
    public bool Manual { get; set; }
    /// <summary>« csv » ou « ldap ».</summary>
    public string Source { get; set; } = "";
}

record ImportRow(string Name, string Place);
record ImportResult(int Total, int Added, int Updated, int Same, int Removed, string[] NewPlaces, string[] Ignored, ImportRow[] Sample, bool Applied);
record CsvEdit(string? Text, bool CreatePlaces, bool Apply);
record LdapImport(bool CreatePlaces, bool Apply);

static class Import
{
    const int Max = 10_000;
    /// <summary>Windows ne garde que 15 caractères dans le nom court d'un PC. « PC-101.exemple.local » et « PC-101$ » désignent PC-101.</summary>
    public static string Key(string name) { var n = name.Trim().Split('.')[0].TrimEnd('$').ToUpperInvariant(); return n.Length > 15 ? n[..15] : n; }
    static bool Valid(string name) => name.Length is > 0 and <= 63 && name.All(c => char.IsLetterOrDigit(c) || c is '-' or '_');

    static readonly string[] Names = ["nom", "nomdupc", "nomduposte", "pc", "poste", "ordinateur", "machine", "name", "computer", "computername", "hostname", "cn", "nomdelordinateur", "netbios", "samaccountname"];
    static readonly string[] Places = ["lieu", "salle", "batiment", "site", "emplacement", "local", "place", "location", "room", "building", "etage"];
    static string Plain(string s) => new(s.Normalize(NormalizationForm.FormD).Where(char.IsAsciiLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>Lit un CSV français ou anglais : séparateur « ; », « , » ou tabulation, avec ou sans titres de colonnes.</summary>
    public static List<ImportRow> Csv(string text)
    {
        var lines = Cells(text.TrimStart('\uFEFF'));
        if (lines.Count == 0) return [];
        int name = Array.FindIndex(lines[0], c => Names.Contains(Plain(c))), place = Array.FindIndex(lines[0], c => Places.Contains(Plain(c)));
        if (name >= 0) lines.RemoveAt(0); else (name, place) = (0, 1); // sans titres : le nom, puis le lieu
        return lines.Select(l => new ImportRow(l.ElementAtOrDefault(name) ?? "", place < 0 ? "" : l.ElementAtOrDefault(place) ?? "")).ToList();
    }

    static List<string[]> Cells(string text)
    {
        var first = text.Split('\n').FirstOrDefault(l => l.Trim() != "") ?? "";
        if (first.StartsWith("sep=", StringComparison.OrdinalIgnoreCase)) { text = text[(text.IndexOf('\n') + 1)..]; first = first[4..]; }
        var sep = new[] { ';', '\t', ',' }.MaxBy(c => first.Count(x => x == c));
        var rows = new List<string[]>(); var row = new List<string>(); var cell = new StringBuilder(); var quoted = false;
        void EndCell() { row.Add(cell.ToString().Trim()); cell.Clear(); }
        void EndRow() { EndCell(); if (row.Any(c => c != "")) rows.Add([.. row]); row.Clear(); }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted) { if (c != '"') cell.Append(c); else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else quoted = false; }
            else if (c == '"' && cell.ToString().Trim() == "") { cell.Clear(); quoted = true; }
            else if (c == sep) EndCell();
            else if (c == '\n') EndRow();
            else if (c != '\r') cell.Append(c);
        }
        EndRow(); return rows;
    }

    /// <summary>Prépare ou applique un import. Il n'enlève jamais un PC déjà installé ni un lieu choisi à la main.</summary>
    public static ImportResult Run(State s, IReadOnlyList<ImportRow> rows, string source, bool createPlaces, bool apply)
    {
        var ignored = new List<string>(); var wanted = new Dictionary<string, ImportRow>();
        foreach (var r in rows)
        {
            var name = r.Name.Trim().Split('.')[0].TrimEnd('$'); var place = r.Place.Trim(); if (place.Length > 80) place = place[..80];
            if (!Valid(name)) ignored.Add(r.Name.Trim() == "" ? "(ligne sans nom)" : r.Name.Trim()[..Math.Min(40, r.Name.Trim().Length)]);
            else if (!wanted.TryAdd(Key(name), new(name, place))) ignored.Add(name + " (en double)");
        }
        if (wanted.Count > Max) throw new InvalidDataException($"Cette liste dépasse {Max} PC.");
        var places = s.Pc.Places.ToDictionary(p => p.Name, p => p.Id, StringComparer.CurrentCultureIgnoreCase);
        var fresh = wanted.Values.Select(r => r.Place).Where(p => p != "" && !places.ContainsKey(p)).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        if (createPlaces) foreach (var p in fresh) places[p] = Guid.NewGuid().ToString("N");
        var known = s.Pc.Known.ToDictionary(k => Key(k.Name)); int added = 0, updated = 0, same = 0, removed = 0;
        var next = new List<KnownPc>();
        foreach (var (key, r) in wanted)
        {
            var place = r.Place == "" ? null : places.GetValueOrDefault(r.Place);
            if (!known.Remove(key, out var old)) { added++; next.Add(new() { Name = r.Name, PlaceId = place, Source = source }); continue; }
            var to = old.Manual || place is null ? old.PlaceId : place;
            if (to == old.PlaceId) same++; else updated++;
            next.Add(new() { Name = r.Name, PlaceId = to, Manual = old.Manual, Source = source });
        }
        // Un PC sorti de l'annuaire quitte la liste d'attente. Un CSV peut être partiel : il ne retire rien.
        var installed = s.Pc.Postes.Select(p => Key(p.Name)).ToHashSet();
        foreach (var (key, k) in known) if (source == "ldap" && k.Source == "ldap" && !installed.Contains(key)) removed++; else next.Add(k);
        if (next.Count > Max) throw new InvalidDataException($"La liste dépasserait {Max} PC.");
        if (apply)
        {
            if (createPlaces) s.Pc.Places.AddRange(fresh.Select(p => new Place { Id = places[p], Name = p }));
            s.Pc.Known = next;
        }
        return new(wanted.Count, added, updated, same, removed, fresh, ignored.Take(30).ToArray(), wanted.Values.Take(8).ToArray(), apply);
    }
}
