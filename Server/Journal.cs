/// <summary>Avertissements et erreurs dans data/journal.txt, pour comprendre un problème sans console.</summary>
sealed class Journal(string path) : ILoggerProvider
{
    readonly Lock gate = new();
    public ILogger CreateLogger(string category) => new Writer(this, category);
    public void Dispose() { }

    void Add(string line)
    {
        lock (gate)
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Move(path, path + ".ancien", true);
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* le journal ne doit jamais arrêter le serveur */ }
    }

    class Writer(Journal journal, string category) : ILogger
    {
        public IDisposable? BeginScope<T>(T state) where T : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning || level == LogLevel.Information && category == "SignTower";
        public void Log<T>(LogLevel level, EventId id, T state, Exception? e, Func<T, Exception?, string> text)
        {
            if (IsEnabled(level)) journal.Add($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {(level >= LogLevel.Error ? "ERREUR" : level == LogLevel.Warning ? "ATTENTION" : "INFO")} {text(state, e)}{(e is null ? "" : Environment.NewLine + e)}");
        }
    }
}
