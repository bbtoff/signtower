using System.Globalization;
using System.IO.Compression;
using System.Text;

record City(string Name, string Region, double Lat, double Lon);

/// <summary>Villes du monde, livrées avec SignTower (GeoNames, CC BY 4.0) : la recherche n'utilise pas internet.</summary>
static class Cities
{
    static readonly Lazy<(string Key, City City)[]> all = new(Load);

    public static City[] Search(string q)
    {
        var k = Key(q);
        if (k.Length < 2) return [];
        return all.Value.Where(c => c.Key.StartsWith(k)).OrderBy(c => c.City.Region.EndsWith("France") ? 0 : 1).ThenBy(c => c.Key.Length).Take(8)
            .Concat(all.Value.Where(c => !c.Key.StartsWith(k) && c.Key.Contains(" " + k)).Take(4)).Take(8).Select(c => c.City).ToArray();
    }

    static (string, City)[] Load()
    {
        using var r = new StreamReader(new GZipStream(typeof(Cities).Assembly.GetManifestResourceStream("villes")!, CompressionMode.Decompress));
        var list = new List<(string, City)>(175000);
        while (r.ReadLine() is { } line)
        {
            var p = line.Split('\t');
            list.Add((Key(p[0]), new City(p[0], p[1], double.Parse(p[2], CultureInfo.InvariantCulture), double.Parse(p[3], CultureInfo.InvariantCulture))));
        }
        return list.ToArray();
    }

    /// <summary>Sans accents, tirets ni majuscules, et « St » vaut « Saint ».</summary>
    static string Key(string s)
    {
        var b = new StringBuilder();
        foreach (var c in s.Trim().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        return string.Join(' ', b.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w switch { "st" => "saint", "ste" => "sainte", _ => w }));
    }
}
