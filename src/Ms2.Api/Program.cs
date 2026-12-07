using System.Text.Json.Serialization;
using Ms2.Api.Clients;
using Ms2.Api.Data;
using Ms2.Api.Endpoints;
using Ms2.Api.Fehlerbehandlung;
using Ms2.Api.OpenApi;
using Ms2.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "MS2 Ticket API";
        document.Info.Version = "v1";
        document.Info.Description =
            "Microservice 2 des Ticketsystems (M324, Team 3): Tickets erfassen (US3). Der Mitarbeiter wird über MS1 geprüft. " +
            "Fehler kommen als ProblemDetails (RFC 9457).";
        // Keine Server-URL: Die Beschreibung gilt für jede Umgebung (lokal, Staging, Produktion)
        document.Servers = [];
        return Task.CompletedTask;
    });
    options.AddOperationTransformer<TicketBeispiele>();
});

// Zahlen nur als JSON-Zahl annehmen ("mitarbeiterId": 7), nicht als Text ("mitarbeiterId": "7"), wie in MS1
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);
builder.Services.AddMs2Datenbank(builder.Configuration);
builder.Services.AddScoped<TicketService>();
// HTTP-Client für MS1 (GET /api/mitarbeiter), Basis-URL aus Ms1:BasisUrl
builder.Services.AddMs1Client();

// Fehler immer als ProblemDetails (RFC 9457) mit verständlicher Meldung
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
// Ungültiges JSON auch ausserhalb von Development als Exception melden, damit ApiExceptionHandler
// eine Meldung pro Feld zurückgeben kann (sonst nur ein leeres 400)
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

var app = builder.Build();

await app.MigriereDatenbankFallsAktiviertAsync();

app.UseExceptionHandler();
app.UseStatusCodePages();

// OpenAPI-Beschreibung unter /openapi/v1.json, in allen Umgebungen (wie MS1), damit das Team
// die Schnittstelle auch in Staging/Produktion nachschlagen kann
app.MapOpenApi();

// Health-Endpunkt fuer Smoke Tests und Monitoring (Ops)
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "ms2" }))
    .WithTags("Betrieb")
    .WithSummary("Health-Check");

app.MapTicketEndpoints();

app.Run();

// Damit WebApplicationFactory<Program> in den Tests darauf zugreifen kann
public partial class Program;
