namespace Ms2.Api.Data;

/// <summary>
/// Sagt dem Health-Check, ob die Datenbank erreichbar ist. Hinter einem Interface,
/// damit die Unit Tests den Zustand vorgeben können und keine Datenbank brauchen.
/// </summary>
public interface IDatenbankStatus
{
    /// <summary>Öffnet testweise eine Verbindung. Wirft nie, sondern gibt bei jedem Fehler <c>false</c> zurück.</summary>
    Task<bool> IstErreichbarAsync(CancellationToken cancellationToken = default);
}

/// <summary>Implementierung von <see cref="IDatenbankStatus"/> mit EF Core.</summary>
public class DatenbankStatus(IServiceProvider services, ILogger<DatenbankStatus> logger) : IDatenbankStatus
{
    /// <summary>
    /// Obergrenze für die Prüfung. Ohne sie wartet der Health-Check bei einer ausgefallenen DB bis zum
    /// Verbindungs-Timeout des Treibers (15 Sekunden) und blockiert Smoke Test und Probes.
    /// </summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public async Task<bool> IstErreichbarAsync(CancellationToken cancellationToken = default)
    {
        using var zeitlimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        zeitlimit.CancelAfter(Timeout);

        try
        {
            // Erst hier auflösen: Fehlt der Connection-String, wirft schon das Erzeugen des DbContext
            var db = services.GetRequiredService<Ms2DbContext>();
            return await db.Database.CanConnectAsync(zeitlimit.Token);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Health-Check: Datenbank nicht erreichbar");
            return false;
        }
    }
}
