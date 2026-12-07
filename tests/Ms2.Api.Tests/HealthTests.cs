using System.Net;
using System.Net.Http.Json;
using Ms2.Api.Endpoints;

namespace Ms2.Api.Tests;

/// <summary>
/// Tests für die Health-Endpunkte (team#34). Die Datenbankprüfung ist durch einen Fake ersetzt,
/// die Tests laufen ohne Datenbank.
/// </summary>
public class HealthTests : IClassFixture<Ms2ApiFactory>
{
    private readonly Ms2ApiFactory _factory;
    private readonly HttpClient _client;

    public HealthTests(Ms2ApiFactory factory)
    {
        _factory = factory;
        _factory.DatenbankStatus.Erreichbar = true;
        _client = factory.CreateClient();
    }

    /// <summary>
    /// Happy Path: Ist die Datenbank erreichbar, antwortet <c>/health</c> mit <c>200</c> und meldet sie als <c>ok</c>.
    /// </summary>
    [Fact]
    public async Task Health_liefert_200_wenn_die_Datenbank_erreichbar_ist()
    {
        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new HealthResponse("ok", "ms2", "ok"), await response.Content.ReadFromJsonAsync<HealthResponse>());
    }

    /// <summary>
    /// Sad Path: Ist die Datenbank nicht erreichbar, antwortet <c>/health</c> mit <c>503</c>.
    /// So wird der Smoke Test nach einem Deployment rot, obwohl der Service selbst läuft.
    /// </summary>
    [Fact]
    public async Task Health_liefert_503_wenn_die_Datenbank_nicht_erreichbar_ist()
    {
        _factory.DatenbankStatus.Erreichbar = false;

        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(
            new HealthResponse("fehler", "ms2", "nicht erreichbar"),
            await response.Content.ReadFromJsonAsync<HealthResponse>());
    }

    /// <summary>
    /// <c>/health/live</c> prüft nur, ob der Prozess läuft, und bleibt auch bei einem Ausfall der Datenbank <c>200</c>.
    /// </summary>
    [Fact]
    public async Task HealthLive_liefert_200_auch_ohne_Datenbank()
    {
        _factory.DatenbankStatus.Erreichbar = false;

        var response = await _client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new HealthResponse("ok", "ms2"), await response.Content.ReadFromJsonAsync<HealthResponse>());
    }
}
