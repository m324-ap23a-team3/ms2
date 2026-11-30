using System.Net.Http.Json;
using System.Text.Json;

namespace Ms2.Api.Clients;

/// <summary>
/// HTTP-Client für MS1 (ms2#3). Fragt den US2-Endpunkt <c>GET /api/mitarbeiter</c> ab und prüft,
/// ob die ID in der Liste vorkommt. MS2 greift nie auf die Datenbank von MS1 zu.
/// </summary>
/// <remarks>
/// Basis-URL aus der Konfiguration <c>Ms1:BasisUrl</c> (Umgebungsvariable <c>Ms1__BasisUrl</c>), siehe
/// <see cref="Ms1ClientExtensions.AddMs1Client"/>. Jeder Fehler beim Aufruf (keine Verbindung, Timeout,
/// Fehlerstatus, unlesbare Antwort, fehlende Basis-URL) wird zu <see cref="Ms1NichtErreichbarException"/>,
/// daraus macht die API <c>503</c> mit Meldung.
/// </remarks>
public class Ms1MitarbeiterClient(HttpClient http, ILogger<Ms1MitarbeiterClient> logger) : IMitarbeiterClient
{
    /// <summary>Route des US2-Endpunkts von MS1, relativ zur Basis-URL.</summary>
    public const string MitarbeiterRoute = "api/mitarbeiter";

    public async Task<bool> ExistiertAsync(int mitarbeiterId, CancellationToken cancellationToken = default)
    {
        if (http.BaseAddress is null)
        {
            throw new Ms1NichtErreichbarException(
                $"Die Basis-URL von MS1 ist nicht konfiguriert. Setze {Ms1ClientExtensions.BasisUrlKonfiguration} " +
                "in appsettings oder als Umgebungsvariable Ms1__BasisUrl.");
        }

        MitarbeiterListe? liste;
        try
        {
            using var response = await http.GetAsync(MitarbeiterRoute, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new Ms1NichtErreichbarException(
                    $"MS1 hat auf GET /{MitarbeiterRoute} mit {(int)response.StatusCode} {response.ReasonPhrase} geantwortet.");
            }

            liste = await response.Content.ReadFromJsonAsync<MitarbeiterListe>(cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new Ms1NichtErreichbarException($"MS1 ist unter {http.BaseAddress} nicht erreichbar: {ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Timeout des HttpClient, nicht Abbruch durch den Aufrufer
            throw new Ms1NichtErreichbarException(
                $"MS1 hat nicht innerhalb von {http.Timeout.TotalSeconds:0} Sekunden geantwortet.", ex);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new Ms1NichtErreichbarException("Die Antwort von MS1 ist kein gültiges JSON im erwarteten Format.", ex);
        }

        if (liste?.Mitarbeiter is null)
        {
            throw new Ms1NichtErreichbarException("Die Antwort von MS1 enthält keine Liste «mitarbeiter».");
        }

        var existiert = liste.Mitarbeiter.Any(m => m.Id == mitarbeiterId);
        logger.LogDebug("Mitarbeiter {MitarbeiterId} in MS1 {Ergebnis}", mitarbeiterId, existiert ? "gefunden" : "nicht gefunden");
        return existiert;
    }

    /// <summary>Ausschnitt aus der Antwort von MS1 (<c>MitarbeiterListeResponse</c>), nur was MS2 braucht.</summary>
    private sealed record MitarbeiterListe(IReadOnlyList<MitarbeiterEintrag>? Mitarbeiter);

    private sealed record MitarbeiterEintrag(int Id);
}

public static class Ms1ClientExtensions
{
    /// <summary>Konfigurationsschlüssel der Basis-URL von MS1, z. B. <c>http://localhost:5181</c>.</summary>
    public const string BasisUrlKonfiguration = "Ms1:BasisUrl";

    /// <summary>Wie lange MS2 höchstens auf MS1 wartet, bevor es mit 503 antwortet.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Registriert <see cref="Ms1MitarbeiterClient"/> als typisierten <see cref="HttpClient"/> für <see cref="IMitarbeiterClient"/>.
    /// Die Basis-URL wird erst beim Erzeugen des Clients gelesen. Fehlt sie, startet die App trotzdem,
    /// und Anfragen, die MS1 brauchen, bekommen 503 mit einem Hinweis auf die fehlende Konfiguration.
    /// </summary>
    public static IServiceCollection AddMs1Client(this IServiceCollection services)
    {
        services.AddHttpClient<IMitarbeiterClient, Ms1MitarbeiterClient>((serviceProvider, http) =>
        {
            var basisUrl = serviceProvider.GetRequiredService<IConfiguration>()[BasisUrlKonfiguration];
            if (!string.IsNullOrWhiteSpace(basisUrl))
            {
                // Abschliessender Slash, damit die relative Route an den Pfad angehängt wird
                http.BaseAddress = new Uri(basisUrl.TrimEnd('/') + "/");
            }

            http.Timeout = Timeout;
        });

        return services;
    }
}
