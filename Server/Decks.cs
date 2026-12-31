using System.Diagnostics;

/// <summary>Présentations (PowerPoint, OpenDocument, Keynote) transformées en PDF par LibreOffice, sans fenêtre.</summary>
class Decks(string dataDir, string? configured, ILogger<Decks> log)
{
    static readonly string[] Extensions = [".ppt", ".pptx", ".pptm", ".pps", ".ppsx", ".ppsm", ".pot", ".potx", ".odp", ".otp", ".fodp", ".sxi", ".key"];
    static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);
    readonly string profile = Path.Combine(dataDir, "libreoffice");

    public static bool Handles(string ext) => Extensions.Contains(ext);

    /// <summary>Cherché à chaque fois : le module peut être installé pendant que le serveur tourne.</summary>
    public string? Program => configured is not null ? (File.Exists(configured) ? configured : null)
        : OperatingSystem.IsWindows()
            ? new[] { Environment.GetEnvironmentVariable("ProgramW6432"), Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramFiles(x86)") }
                .Where(p => !string.IsNullOrEmpty(p)).Select(p => Path.Combine(p!, "LibreOffice", "program", "soffice.exe")).FirstOrDefault(File.Exists)
            : new[] { "/usr/bin/soffice" }.FirstOrDefault(File.Exists);

    /// <summary>Rend le chemin du PDF, à placer dans un dossier de travail que l'appelant supprime.</summary>
    public async Task<string> ToPdf(string source, string work, CancellationToken ct)
    {
        var program = Program ?? throw new ConversionFailed(OperatingSystem.IsLinux() ? "La conversion des présentations n'est pas installée sur le serveur. Importez la présentation en PDF." : "La conversion des présentations n'est pas installée sur le serveur. Installez-la depuis la fenêtre « État du serveur », puis cliquez sur Réessayer. Sinon, importez la présentation en PDF.");
        Prepare();
        Directory.CreateDirectory(work);
        var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = work };
        foreach (var a in (string[])["--headless", "--norestore", "--nolockcheck", "--nodefault", "--nofirststartwizard", "-env:UserInstallation=" + new Uri(profile).AbsoluteUri,
            "--convert-to", "pdf:impress_pdf_Export", "--outdir", work, source]) info.ArgumentList.Add(a);
        using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
        time.CancelAfter(Limit);
        using var p = Process.Start(info)!;
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        using var kill = time.Token.Register(() => { try { p.Kill(true); } catch (InvalidOperationException) { } });
        var text = await Task.WhenAll(p.StandardError.ReadToEndAsync(CancellationToken.None), p.StandardOutput.ReadToEndAsync(CancellationToken.None));
        await p.WaitForExitAsync(CancellationToken.None);
        ct.ThrowIfCancellationRequested();
        if (time.IsCancellationRequested) throw new ConversionFailed("Cette présentation est trop longue à convertir. Exportez-la en PDF, puis importez le PDF.");
        var pdf = Path.Combine(work, Path.GetFileNameWithoutExtension(source) + ".pdf");
        if (File.Exists(pdf)) return pdf;
        log.LogWarning("LibreOffice ({Code}) : {Text}", p.ExitCode, string.Join(' ', text).Trim());
        throw new ConversionFailed(Path.GetExtension(source) == ".key"
            ? "Ce fichier Keynote n'a pas pu être lu. Dans Keynote, faites Fichier, Exporter vers, PDF, puis importez le PDF."
            : "Cette présentation est abîmée ou protégée par un mot de passe. Vous pouvez aussi l'exporter en PDF, puis importer le PDF.");
    }

    /// <summary>Une présentation reçue ne doit ni lancer de macro, ni aller chercher des éléments ailleurs.</summary>
    void Prepare()
    {
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(profile, "user")).FullName, "registrymodifications.xcu");
        if (File.Exists(file)) return;
        static string Item(string path, string name, string value) => $"<item oor:path=\"{path}\"><prop oor:name=\"{name}\" oor:op=\"fuse\"><value>{value}</value></prop></item>\n";
        const string scripting = "/org.openoffice.Office.Common/Security/Scripting";
        File.WriteAllText(file, "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<oor:items xmlns:oor=\"http://openoffice.org/2001/registry\" xmlns:xs=\"http://www.w3.org/2001/XMLSchema\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">\n"
            + Item(scripting, "DisableMacrosExecution", "true") + Item(scripting, "MacroSecurityLevel", "3") + Item(scripting, "BlockUntrustedRefererLinks", "true") + Item(scripting, "DisableActiveContent", "true") + "</oor:items>\n");
    }
}
