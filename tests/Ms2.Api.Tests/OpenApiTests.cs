using System.Net;
using System.Text.Json.Nodes;

namespace Ms2.Api.Tests;

/// <summary>
/// Prüft die OpenAPI-Beschreibung unter <c>/openapi/v1.json</c> (ms2#8). Sie muss <c>POST /api/tickets</c>
/// mit Beispielen für Request und alle Antworten enthalten, auch für die Fehlerfälle.
/// </summary>
public class OpenApiTests(Ms2ApiFactory factory) : IClassFixture<Ms2ApiFactory>
{
    private async Task<JsonNode> LadeDokumentAsync()
    {
        var response = await factory.CreateClient().GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    /// <summary>
    /// Happy Path: POST (US3) auf <c>/api/tickets</c> ist mit Zusammenfassung beschrieben.
    /// </summary>
    [Fact]
    public async Task Endpunkt_ist_beschrieben()
    {
        var dokument = await LadeDokumentAsync();

        var post = dokument["paths"]!["/api/tickets"]!["post"]!;
        Assert.StartsWith("US3", post["summary"]!.GetValue<string>());
    }

    /// <summary>
    /// Happy Path: Für jeden Statuscode gibt es mindestens ein Beispiel, auch für die Fehlerfälle 400 und 503.
    /// </summary>
    [Theory]
    [InlineData("201", "application/json")]
    [InlineData("400", "application/problem+json")]
    [InlineData("503", "application/problem+json")]
    public async Task Jede_Antwort_hat_ein_Beispiel(string statusCode, string mediaType)
    {
        var dokument = await LadeDokumentAsync();

        var beispiele = dokument["paths"]!["/api/tickets"]!["post"]!["responses"]![statusCode]!["content"]![mediaType]!["examples"];

        Assert.NotNull(beispiele);
        Assert.NotEmpty(beispiele.AsObject());
    }

    /// <summary>
    /// Sad Path dokumentiert: Die 400-Beispiele zeigen den unbekannten Mitarbeiter (Prüfung über MS1),
    /// die 503-Beispiele den Ausfall von MS1.
    /// </summary>
    [Theory]
    [InlineData("400", "UnbekannterMitarbeiter")]
    [InlineData("503", "Ms1NichtErreichbar")]
    public async Task Fehlerfaelle_mit_MS1_sind_dokumentiert(string statusCode, string beispiel)
    {
        var dokument = await LadeDokumentAsync();

        var wert = dokument["paths"]!["/api/tickets"]!["post"]!["responses"]![statusCode]!["content"]!["application/problem+json"]!["examples"]![beispiel]!["value"]!;

        Assert.Equal(int.Parse(statusCode), wert["status"]!.GetValue<int>());
    }

    /// <summary>
    /// Happy Path: Der Request-Body hat Beispiele, darunter eines mit Review- und Done-Datum in UTC.
    /// </summary>
    [Fact]
    public async Task Request_hat_Beispiel_mit_Daten_in_UTC()
    {
        var dokument = await LadeDokumentAsync();

        var beispiel = dokument["paths"]!["/api/tickets"]!["post"]!["requestBody"]!["content"]!["application/json"]!["examples"]!["DoneMitDaten"]!["value"]!;

        Assert.Equal("Done", beispiel["status"]!.GetValue<string>());
        Assert.EndsWith("Z", beispiel["doneDatum"]!.GetValue<string>());
    }
}
