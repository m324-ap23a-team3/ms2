using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Ms2.Api.Data;

namespace Ms2.Api.Endpoints;

/// <summary>
/// Antwort der Health-Endpunkte.
/// </summary>
/// <param name="Status"><c>ok</c> oder <c>fehler</c>.</param>
/// <param name="Service">Name des Service, hier <c>ms2</c>.</param>
/// <param name="Datenbank"><c>ok</c> oder <c>nicht erreichbar</c>. Fehlt bei <c>/health/live</c>, weil dort nichts geprüft wird.</param>
public record HealthResponse(
    string Status,
    string Service,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Datenbank = null);

/// <summary>
/// Health-Endpunkte für Smoke Tests, Probes und Monitoring (team#34).
/// </summary>
public static class HealthEndpoints
{
    public const string Service = "ms2";

    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        var gruppe = app.MapGroup("/health").WithTags("Betrieb");

        // Bereit, Anfragen zu bearbeiten? Prüft auch die Datenbank: Der Smoke Test nach einem Deployment
        // soll rot werden, wenn der Service läuft, aber seine DB nicht erreicht.
        gruppe.MapGet("", BereitAsync)
            .WithName("Health")
            .WithSummary("Health-Check mit Datenbank")
            .WithDescription("200, wenn der Service läuft und seine Datenbank erreicht. Sonst 503 mit `datenbank: nicht erreichbar`.")
            .Produces<HealthResponse>(StatusCodes.Status503ServiceUnavailable);

        // Läuft der Prozess? Ohne Datenbank, damit ein Orchestrator den Service bei einem DB-Ausfall
        // nicht neu startet (ein Neustart behebt den Ausfall nicht).
        gruppe.MapGet("/live", () => TypedResults.Ok(new HealthResponse("ok", Service)))
            .WithName("HealthLive")
            .WithSummary("Liveness ohne Datenbank");

        return app;
    }

    internal static async Task<Results<Ok<HealthResponse>, JsonHttpResult<HealthResponse>>> BereitAsync(
        IDatenbankStatus datenbank,
        CancellationToken cancellationToken)
    {
        if (await datenbank.IstErreichbarAsync(cancellationToken))
        {
            return TypedResults.Ok(new HealthResponse("ok", Service, "ok"));
        }

        return TypedResults.Json(
            new HealthResponse("fehler", Service, "nicht erreichbar"),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}
