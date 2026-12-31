record Alert(string Id, string Login, DateTimeOffset Since);

/// <summary>Signale les écrans qui ont déjà fonctionné et ne donnent plus de nouvelles.</summary>
class Watch(Store store, ILogger<Watch> log) : BackgroundService
{
    static readonly TimeSpan Silence = TimeSpan.FromMinutes(2);
    readonly DateTimeOffset started = DateTimeOffset.UtcNow;

    public Alert[] Lost(State s)
    {
        var limit = DateTimeOffset.UtcNow - Silence;
        return started > limit ? [] : s.Screens.Where(x => x.LastSeen < limit).Select(x => new Alert(x.Id, x.Login, x.LastSeen!.Value)).ToArray();
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var known = new HashSet<string>();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        while (await timer.WaitForNextTickAsync(stop))
        {
            var lost = store.Read(Lost).Select(a => a.Login).ToHashSet();
            foreach (var x in lost.Except(known)) log.LogWarning("L'écran « {Ecran} » ne répond plus.", x);
            foreach (var x in known.Except(lost)) log.LogWarning("L'écran « {Ecran} » répond de nouveau.", x);
            known = lost;
        }
    }
}
