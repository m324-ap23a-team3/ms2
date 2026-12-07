using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Ms2.Api.Contracts;
using Ms2.Api.Models;

namespace Ms2.Api.Tests.US3;

/// <summary>
/// API-Tests für US3 <c>POST /api/tickets</c>: prüfen den ganzen HTTP-Weg (Statuscode, JSON-Format,
/// Fehlermeldungen). Die API läuft im Speicher (<see cref="Ms2ApiFactory"/>), Datenbank und MS1 sind durch Fakes ersetzt.
/// Die vollständigen Unit Tests mit Testdoku folgen in ms2#6.
/// </summary>
public class TicketErfassenApiTests : IClassFixture<Ms2ApiFactory>
{
    private const string Route = "/api/tickets";
    private const int VorhandenerMitarbeiter = 7;
    private readonly Ms2ApiFactory _factory;
    private readonly HttpClient _client;

    public TicketErfassenApiTests(Ms2ApiFactory factory)
    {
        _factory = factory;
        _factory.Repository.Zuruecksetzen();
        _factory.MitarbeiterClient.Zuruecksetzen(VorhandenerMitarbeiter);
        _client = factory.CreateClient();
    }

    /// <summary>
    /// Happy Path (AK1–3, 6, 8): Ein gültiges Ticket mit einem Mitarbeiter, den es in MS1 gibt, ergibt
    /// <c>201 Created</c>, und die Antwort enthält das Ticket mit der vergebenen ID und allen Details.
    /// </summary>
    [Fact]
    public async Task Post_gueltig_liefert_201_mit_allen_Details()
    {
        var response = await _client.PostAsJsonAsync(Route, new
        {
            status = "Open",
            titel = "Drucker defekt",
            beschreibung = "Der Drucker im 2. Stock druckt nicht.",
            mitarbeiterId = VorhandenerMitarbeiter,
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var ticket = await response.Content.ReadFromJsonAsync<TicketResponse>();
        Assert.Equal(
            new TicketResponse(1, "Open", "Drucker defekt", "Der Drucker im 2. Stock druckt nicht.", null, null, VorhandenerMitarbeiter),
            ticket);
        Assert.Single(_factory.Repository.Gespeichert);
    }

    /// <summary>
    /// Happy Path (AK1): Alle vier Statuswerte werden angenommen, auch in der Schreibweise der Spezifikation
    /// («In Progress») und unabhängig von Gross-/Kleinschreibung. Die Beschreibung darf fehlen (AK3).
    /// </summary>
    [Theory]
    [InlineData("Open", TicketStatus.Open)]
    [InlineData("InProgress", TicketStatus.InProgress)]
    [InlineData("In Progress", TicketStatus.InProgress)]
    [InlineData("review", TicketStatus.Review)]
    [InlineData("Done", TicketStatus.Done)]
    public async Task Post_nimmt_alle_vier_Statuswerte_an(string status, TicketStatus erwartet)
    {
        var response = await _client.PostAsJsonAsync(Route, new { status, titel = "Test", mitarbeiterId = VorhandenerMitarbeiter });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var ticket = await response.Content.ReadFromJsonAsync<TicketResponse>();
        Assert.Equal(erwartet.ToString(), ticket!.Status);
        Assert.Null(ticket.Beschreibung);
    }

    /// <summary>
    /// Sad Path (AK6): Gibt es den Mitarbeiter in MS1 nicht, kommt <c>400 Bad Request</c> als ProblemDetails
    /// mit einer Meldung beim Feld <c>mitarbeiterId</c>. Es wird nichts gespeichert.
    /// </summary>
    [Fact]
    public async Task Post_mit_unbekanntem_Mitarbeiter_liefert_400_mit_Meldung_beim_Feld()
    {
        var response = await _client.PostAsJsonAsync(Route, new { status = "Open", titel = "Test", mitarbeiterId = 99 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains("keinen Mitarbeiter mit der ID 99", Assert.Single(problem!.Errors["mitarbeiterId"]));
        Assert.Empty(_factory.Repository.Gespeichert);
    }

    /// <summary>
    /// Sad Path (AK1, 2, 6): Fehlen alle Felder, enthält die 400-Antwort für jedes Pflichtfeld eine Meldung
    /// (die Beschreibung ist optional). MS1 wird dafür gar nicht erst gefragt.
    /// </summary>
    [Fact]
    public async Task Post_leeres_Objekt_liefert_400_mit_allen_Pflichtfeldern()
    {
        var response = await _client.PostAsJsonAsync(Route, new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(["mitarbeiterId", "status", "titel"], problem!.Errors.Keys.Order());
        Assert.Equal(0, _factory.MitarbeiterClient.Aufrufe);
        Assert.Empty(_factory.Repository.Gespeichert);
    }

    /// <summary>
    /// Sad Path (AK1): Ein unbekannter Status, auch eine Zahl als Text, ergibt <c>400</c>
    /// mit den erlaubten Werten in der Meldung.
    /// </summary>
    [Theory]
    [InlineData("Geschlossen")]
    [InlineData("1")]
    public async Task Post_mit_unbekanntem_Status_liefert_400_mit_erlaubten_Werten(string status)
    {
        var response = await _client.PostAsJsonAsync(Route, new { status, titel = "Test", mitarbeiterId = VorhandenerMitarbeiter });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains("Open, InProgress, Review, Done", Assert.Single(problem!.Errors["status"]));
    }

    /// <summary>
    /// Sad Path: Ein falscher Datentyp (<c>"mitarbeiterId": "sieben"</c>) oder kaputtes JSON ergibt
    /// <c>400</c> mit einer Meldung beim betroffenen Feld statt eines leeren Fehlers.
    /// </summary>
    [Theory]
    [InlineData("""{"status":"Open","titel":"Test","mitarbeiterId":"sieben"}""", "mitarbeiterId")]
    [InlineData("{kaputt", "body")]
    public async Task Post_mit_unlesbarem_Request_liefert_400_mit_Meldung(string json, string feld)
    {
        var response = await _client.PostAsync(Route, new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains(feld, problem!.Errors.Keys);
    }

    /// <summary>
    /// Sad Path (AK6): Ist MS1 nicht erreichbar, kann der Mitarbeiter nicht geprüft werden. Die API antwortet
    /// mit <c>503</c> und einer Meldung, und es wird nichts gespeichert.
    /// </summary>
    [Fact]
    public async Task Post_bei_nicht_erreichbarem_MS1_liefert_503_und_speichert_nichts()
    {
        _factory.MitarbeiterClient.NichtErreichbar = true;

        var response = await _client.PostAsJsonAsync(Route, new { status = "Open", titel = "Test", mitarbeiterId = VorhandenerMitarbeiter });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("MS1 nicht erreichbar", problem!.Detail);
        Assert.Empty(_factory.Repository.Gespeichert);
    }

    /// <summary>
    /// Sad Path: Fällt die Datenbank beim Speichern aus, antwortet die API mit <c>503</c>
    /// und einer Meldung ohne technische Details.
    /// </summary>
    [Fact]
    public async Task Post_bei_Datenbankfehler_liefert_503()
    {
        _factory.Repository.Fehler = new InvalidOperationException("Unable to connect to any of the specified MySQL hosts.");

        var response = await _client.PostAsJsonAsync(Route, new { status = "Open", titel = "Test", mitarbeiterId = VorhandenerMitarbeiter });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("Datenbankfehler", problem!.Detail);
        Assert.DoesNotContain("MySQL", problem.Detail);
    }

    /// <summary>
    /// Happy Path (AK4, 5, 7): Ein Ticket im Status Done darf Review- und Done-Datum haben.
    /// Beide werden gespeichert und in UTC (mit <c>Z</c>) zurückgegeben.
    /// </summary>
    [Fact]
    public async Task Post_Done_mit_beiden_Daten_liefert_201_mit_UTC()
    {
        var response = await _client.PostAsJsonAsync(Route, new
        {
            status = "Done",
            titel = "Test",
            mitarbeiterId = VorhandenerMitarbeiter,
            reviewDatum = "2026-11-23T09:00:00Z",
            doneDatum = "2026-11-23T10:15:00Z",
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"reviewDatum\":\"2026-11-23T09:00:00Z\"", json);
        Assert.Contains("\"doneDatum\":\"2026-11-23T10:15:00Z\"", json);
        var gespeichert = Assert.Single(_factory.Repository.Gespeichert);
        Assert.Equal(new DateTime(2026, 11, 23, 10, 15, 0, DateTimeKind.Utc), gespeichert.DoneDatum);
        Assert.Equal(DateTimeKind.Utc, gespeichert.DoneDatum!.Value.Kind);
    }

    /// <summary>
    /// Happy Path (AK4): Ein Zeitpunkt mit Offset (hier Schweizer Winterzeit, +01:00) wird nach UTC umgerechnet.
    /// Im Status Review ist das Review-Datum erlaubt.
    /// </summary>
    [Fact]
    public async Task Post_Review_mit_Offset_wird_nach_UTC_umgerechnet()
    {
        var response = await _client.PostAsJsonAsync(Route, new
        {
            status = "Review",
            titel = "Test",
            mitarbeiterId = VorhandenerMitarbeiter,
            reviewDatum = "2026-11-23T10:00:00+01:00",
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var ticket = await response.Content.ReadFromJsonAsync<TicketResponse>();
        Assert.Equal(new DateTime(2026, 11, 23, 9, 0, 0, DateTimeKind.Utc), ticket!.ReviewDatum);
        Assert.Null(ticket.DoneDatum);
    }

    /// <summary>
    /// Sad Path (AK7, 9): Ein Datum, dessen Statuswechsel noch nicht erfolgt ist, ergibt <c>400</c> mit einer
    /// Meldung beim betroffenen Feld. Das Review-Datum braucht Status Review oder Done, das Done-Datum Status Done.
    /// </summary>
    [Theory]
    [InlineData("Open", "reviewDatum", "Review oder Done")]
    [InlineData("InProgress", "reviewDatum", "Review oder Done")]
    [InlineData("Open", "doneDatum", "Status Done")]
    [InlineData("Review", "doneDatum", "Status Done")]
    public async Task Post_mit_Datum_vor_dem_Statuswechsel_liefert_400(string status, string feld, string erwartet)
    {
        var request = new Dictionary<string, object>
        {
            ["status"] = status,
            ["titel"] = "Test",
            ["mitarbeiterId"] = VorhandenerMitarbeiter,
            [feld] = "2026-11-23T10:15:00Z",
        };

        var response = await _client.PostAsJsonAsync(Route, request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        var meldung = Assert.Single(Assert.Single(problem!.Errors).Value);
        Assert.Equal(feld, problem.Errors.Keys.Single());
        Assert.Contains(erwartet, meldung);
        Assert.Contains($"Der Status ist {status}", meldung);
        Assert.Empty(_factory.Repository.Gespeichert);
    }

    /// <summary>
    /// Sad Path (AK4, 5, 9): Ein Datum ohne Zeitzone ist nicht eindeutig UTC, ein Datum in anderem Format ist
    /// kein gültiger Zeitpunkt. Beides ergibt <c>400</c> mit einem Beispiel für das richtige Format.
    /// </summary>
    [Theory]
    [InlineData("2026-11-23T10:15:00", "hat keine Zeitzone")]
    [InlineData("23.11.2026 10:15", "kein gültiger Zeitpunkt")]
    [InlineData("2026-02-30T10:15:00Z", "kein gültiger Zeitpunkt")]
    public async Task Post_mit_ungueltigem_Datum_liefert_400_mit_Beispiel(string doneDatum, string erwartet)
    {
        var response = await _client.PostAsJsonAsync(Route, new
        {
            status = "Done",
            titel = "Test",
            mitarbeiterId = VorhandenerMitarbeiter,
            doneDatum,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        var meldung = Assert.Single(problem!.Errors["doneDatum"]);
        Assert.Contains(erwartet, meldung);
        Assert.Contains("2026-11-23T10:15:00Z", meldung);
    }

    /// <summary>
    /// Sad Path (AK9): Mehrere Fehler auf einmal ergeben eine Meldung pro Feld, hier fehlender Mitarbeiter
    /// und ein Done-Datum bei Status Open.
    /// </summary>
    [Fact]
    public async Task Post_mit_fehlendem_Mitarbeiter_und_falschem_Datum_liefert_beide_Meldungen()
    {
        var response = await _client.PostAsJsonAsync(Route, new { status = "Open", titel = "Test", doneDatum = "2026-11-23T10:15:00Z" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Equal(["doneDatum", "mitarbeiterId"], problem!.Errors.Keys.Order());
    }
}
