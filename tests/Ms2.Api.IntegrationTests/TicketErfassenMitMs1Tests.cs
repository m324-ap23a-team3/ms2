using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ms2.Api.Clients;
using Ms2.Api.Contracts;
using Ms2.Api.Data;

namespace Ms2.Api.IntegrationTests;

/// <summary>
/// Integrationstests US3 <c>POST /api/tickets</c> gegen das echte MS1 (ms2#14). MS2 läuft im Speicher mit dem echten
/// <see cref="Ms1MitarbeiterClient"/> und der echten DB von MS2. MS1 läuft im Container mit eigener DB
/// (<c>docker-compose.integration.yml</c>). Ausführen: <c>./integrationstest.sh</c>.
/// </summary>
[Collection(IntegrationsCollection.Name)]
[Trait("Category", "Integration")]
public class TicketErfassenMitMs1Tests(IntegrationsUmgebung umgebung)
{
    private const string Route = "/api/tickets";

    /// <summary>
    /// Happy Path: Ein Mitarbeiter, der vorher über MS1 erfasst wurde, bekommt ein Ticket.
    /// MS2 fragt das echte MS1, antwortet mit <c>201</c> und speichert das Ticket in seiner DB.
    /// </summary>
    [Fact]
    public async Task Ticket_mit_gueltigem_Mitarbeiter_aus_MS1_wird_erstellt()
    {
        var mitarbeiterId = await umgebung.ErfasseMitarbeiterInMs1Async("Gueltig");
        using var ms2 = umgebung.Ms2.CreateClient();

        var response = await ms2.PostAsJsonAsync(Route, new
        {
            status = "Open",
            titel = "Drucker defekt",
            beschreibung = "Integrationstest MS2 -> MS1",
            mitarbeiterId,
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var ticket = await response.Content.ReadFromJsonAsync<TicketResponse>();
        Assert.NotNull(ticket);
        Assert.True(ticket.Id > 0);
        Assert.Equal(mitarbeiterId, ticket.MitarbeiterId);
        Assert.Equal("Open", ticket.Status);

        var gespeichert = await LadeTicketAsync(ticket.Id);
        Assert.NotNull(gespeichert);
        Assert.Equal(mitarbeiterId, gespeichert.MitarbeiterId);
        Assert.Equal("Drucker defekt", gespeichert.Titel);
    }

    /// <summary>
    /// Sad Path: Eine ID, die MS1 nicht kennt (höher als jede vorhandene), wird abgelehnt:
    /// <c>400</c> mit Meldung bei <c>mitarbeiterId</c>, und es wird nichts gespeichert.
    /// </summary>
    [Fact]
    public async Task Ticket_mit_unbekanntem_Mitarbeiter_wird_abgelehnt()
    {
        await umgebung.ErfasseMitarbeiterInMs1Async("Vorhanden");
        var unbekannteId = await umgebung.HoechsteMitarbeiterIdInMs1Async() + 1000;
        var vorher = await AnzahlTicketsAsync();
        using var ms2 = umgebung.Ms2.CreateClient();

        var response = await ms2.PostAsJsonAsync(Route, new
        {
            status = "Open",
            titel = "Ticket für Unbekannt",
            mitarbeiterId = unbekannteId,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var meldung = problem.RootElement.GetProperty("errors").GetProperty("mitarbeiterId")[0].GetString();
        Assert.Contains($"keinen Mitarbeiter mit der ID {unbekannteId}", meldung);
        Assert.Equal(vorher, await AnzahlTicketsAsync());
    }

    /// <summary>
    /// Sad Path: MS1 ist nicht erreichbar (MS2 zeigt auf einen Port, auf dem nichts läuft).
    /// MS2 antwortet mit <c>503</c> und einer Meldung, die MS1 nennt, und speichert nichts.
    /// </summary>
    [Fact]
    public async Task MS1_nicht_erreichbar_ergibt_503_mit_Meldung()
    {
        await using var ms2OhneMs1 = new Ms2Factory("http://127.0.0.1:1", umgebung.Ms2Datenbank);
        using var ms2 = ms2OhneMs1.CreateClient();
        var vorher = await AnzahlTicketsAsync();

        var response = await ms2.PostAsJsonAsync(Route, new
        {
            status = "Open",
            titel = "MS1 ist weg",
            mitarbeiterId = 1,
        });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains("MS1 nicht erreichbar", problem.RootElement.GetProperty("detail").GetString());
        Assert.Equal(vorher, await AnzahlTicketsAsync());
    }

    private async Task<Models.Ticket?> LadeTicketAsync(int id)
    {
        await using var scope = umgebung.Ms2.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Ms2DbContext>();
        return await db.Tickets.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id);
    }

    private async Task<int> AnzahlTicketsAsync()
    {
        await using var scope = umgebung.Ms2.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<Ms2DbContext>().Tickets.CountAsync();
    }
}
