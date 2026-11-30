using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Ms2.Api.Clients;

namespace Ms2.Api.Tests.Clients;

/// <summary>
/// Unit Tests für <see cref="Ms1MitarbeiterClient"/> (ms2#3). Statt MS1 antwortet ein <see cref="StubHandler"/>,
/// die Tests brauchen also kein laufendes MS1. Der Aufruf gegen das echte MS1 ist in den Integrationstests (ms2#14).
/// </summary>
public class Ms1MitarbeiterClientTests
{
    private const string Ms1Url = "http://ms1.test";

    private const string ListeMitDreiMitarbeitern = """
        {"anzahl":3,"meldung":"3 Mitarbeiter gefunden.","mitarbeiter":[
          {"id":1,"vorname":"Max","nachname":"Muster","beitrittsdatum":"15.05.2021","skilllevel":4},
          {"id":2,"vorname":"Eva","nachname":"Beispiel","beitrittsdatum":"01.02.2020","skilllevel":2},
          {"id":7,"vorname":"Ali","nachname":"Test","beitrittsdatum":"03.03.2023","skilllevel":5}]}
        """;

    private static Ms1MitarbeiterClient ErstelleClient(StubHandler handler, string? basisUrl = Ms1Url) =>
        new(new HttpClient(handler) { BaseAddress = basisUrl is null ? null : new Uri(basisUrl + "/") },
            NullLogger<Ms1MitarbeiterClient>.Instance);

    /// <summary>Happy Path: Die ID steht in der Liste von MS1, der Client meldet «existiert».</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public async Task Vorhandene_ID_ergibt_true(int id)
    {
        var client = ErstelleClient(StubHandler.Json(ListeMitDreiMitarbeitern));

        Assert.True(await client.ExistiertAsync(id));
    }

    /// <summary>Sad Path: Die ID fehlt in der Liste, der Client meldet «existiert nicht» (MS2 antwortet mit 400).</summary>
    [Fact]
    public async Task Unbekannte_ID_ergibt_false()
    {
        var client = ErstelleClient(StubHandler.Json(ListeMitDreiMitarbeitern));

        Assert.False(await client.ExistiertAsync(3));
    }

    /// <summary>Sad Path: MS1 hat noch keine Mitarbeiter (leere Liste mit Meldung), also existiert keiner.</summary>
    [Fact]
    public async Task Leere_Liste_ergibt_false()
    {
        var client = ErstelleClient(StubHandler.Json("""{"anzahl":0,"meldung":"Es sind noch keine Mitarbeiter erfasst.","mitarbeiter":[]}"""));

        Assert.False(await client.ExistiertAsync(1));
    }

    /// <summary>Der Client ruft den US2-Endpunkt <c>GET /api/mitarbeiter</c> unter der konfigurierten Basis-URL auf.</summary>
    [Theory]
    [InlineData("http://ms1.test")]
    [InlineData("http://ms1.test/")]
    [InlineData("http://proxy.test/ms1")]
    public async Task Ruft_GET_api_mitarbeiter_unter_der_Basis_URL_auf(string basisUrl)
    {
        var handler = StubHandler.Json(ListeMitDreiMitarbeitern);
        var client = ErstelleClient(handler, basisUrl.TrimEnd('/'));

        await client.ExistiertAsync(1);

        var anfrage = Assert.Single(handler.Anfragen);
        Assert.Equal(HttpMethod.Get, anfrage.Method);
        Assert.Equal(basisUrl.TrimEnd('/') + "/api/mitarbeiter", anfrage.RequestUri!.ToString());
    }

    /// <summary>Sad Path: MS1 antwortet mit einem Fehlerstatus (z. B. 503, weil seine DB fehlt). MS2 muss mit 503 antworten.</summary>
    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Fehlerstatus_von_MS1_ergibt_Ms1NichtErreichbar(HttpStatusCode status)
    {
        var client = ErstelleClient(new StubHandler(_ => new HttpResponseMessage(status)));

        var ex = await Assert.ThrowsAsync<Ms1NichtErreichbarException>(() => client.ExistiertAsync(1));
        Assert.Contains(((int)status).ToString(), ex.Message);
    }

    /// <summary>Sad Path: Keine Verbindung zu MS1 (Container gestoppt, falsche URL).</summary>
    [Fact]
    public async Task Keine_Verbindung_ergibt_Ms1NichtErreichbar()
    {
        var client = ErstelleClient(new StubHandler(_ => throw new HttpRequestException("Connection refused")));

        var ex = await Assert.ThrowsAsync<Ms1NichtErreichbarException>(() => client.ExistiertAsync(1));
        Assert.IsType<HttpRequestException>(ex.InnerException);
    }

    /// <summary>Sad Path: MS1 antwortet nicht rechtzeitig. Der Timeout des HttpClient wird zu «nicht erreichbar».</summary>
    [Fact]
    public async Task Timeout_ergibt_Ms1NichtErreichbar()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var client = new Ms1MitarbeiterClient(
            new HttpClient(handler) { BaseAddress = new Uri(Ms1Url + "/"), Timeout = TimeSpan.FromMilliseconds(100) },
            NullLogger<Ms1MitarbeiterClient>.Instance);

        var ex = await Assert.ThrowsAsync<Ms1NichtErreichbarException>(() => client.ExistiertAsync(1));
        Assert.Contains("nicht innerhalb", ex.Message);
    }

    /// <summary>Bricht der Aufrufer ab (z. B. Client von MS2 trennt die Verbindung), bleibt es ein Abbruch und wird nicht zu 503.</summary>
    [Fact]
    public async Task Abbruch_durch_Aufrufer_bleibt_Abbruch()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var client = ErstelleClient(handler);
        using var abbruch = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ExistiertAsync(1, abbruch.Token));
    }

    /// <summary>Sad Path: Die Antwort von MS1 ist kein JSON im erwarteten Format.</summary>
    [Theory]
    [InlineData("kein json")]
    [InlineData("""{"mitarbeiter":"falscher Typ"}""")]
    [InlineData("""{"anzahl":0}""")]
    [InlineData("null")]
    public async Task Unerwartete_Antwort_ergibt_Ms1NichtErreichbar(string body)
    {
        var client = ErstelleClient(StubHandler.Json(body));

        await Assert.ThrowsAsync<Ms1NichtErreichbarException>(() => client.ExistiertAsync(1));
    }

    /// <summary>Sad Path: Ohne konfigurierte Basis-URL wird MS1 gar nicht aufgerufen, die Meldung nennt die fehlende Einstellung.</summary>
    [Fact]
    public async Task Fehlende_Basis_URL_ergibt_Ms1NichtErreichbar_mit_Hinweis()
    {
        var handler = StubHandler.Json(ListeMitDreiMitarbeitern);
        var client = ErstelleClient(handler, basisUrl: null);

        var ex = await Assert.ThrowsAsync<Ms1NichtErreichbarException>(() => client.ExistiertAsync(1));
        Assert.Contains("Ms1:BasisUrl", ex.Message);
        Assert.Empty(handler.Anfragen);
    }

    /// <summary>
    /// <see cref="Ms1ClientExtensions.AddMs1Client"/> registriert den echten Client mit Basis-URL aus <c>Ms1:BasisUrl</c>
    /// und dem Timeout von 5 Sekunden.
    /// </summary>
    [Fact]
    public void AddMs1Client_liest_Basis_URL_aus_der_Konfiguration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Ms1:BasisUrl"] = "http://ms1:8080" })
            .Build();
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddLogging();

        services.AddMs1Client();
        using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredService<IMitarbeiterClient>();

        Assert.IsType<Ms1MitarbeiterClient>(client);
        var http = provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IMitarbeiterClient));
        Assert.Equal(new Uri("http://ms1:8080/"), http.BaseAddress);
        Assert.Equal(TimeSpan.FromSeconds(5), http.Timeout);
    }

    /// <summary>Gibt vorbereitete Antworten zurück und merkt sich die Anfragen.</summary>
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> antwort) : HttpMessageHandler
    {
        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> antwort)
            : this((request, _) => Task.FromResult(antwort(request)))
        {
        }

        public List<HttpRequestMessage> Anfragen { get; } = [];

        public static StubHandler Json(string body) => new(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Anfragen.Add(request);
            return antwort(request, cancellationToken);
        }
    }
}
