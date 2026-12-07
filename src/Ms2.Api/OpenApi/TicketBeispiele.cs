using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Ms2.Api.OpenApi;

/// <summary>
/// Ergänzt die OpenAPI-Beschreibung von <c>POST /api/tickets</c> (US3) um Beispiele für Request und Antworten,
/// inklusive der Fehlerfälle 400 und 503 (ms2#8). Die Meldungen entsprechen denen aus <c>TicketService</c>
/// und <c>ApiExceptionHandler</c>.
/// </summary>
public sealed class TicketBeispiele : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (operation.OperationId == "TicketErfassen")
        {
            BeispieleErfassen(operation);
        }

        return Task.CompletedTask;
    }

    private static void BeispieleErfassen(OpenApiOperation operation)
    {
        if (operation.RequestBody?.Content?.TryGetValue("application/json", out var request) == true)
        {
            request.Examples = new Dictionary<string, IOpenApiExample>
            {
                ["Open"] = Beispiel("Neues Ticket mit Status Open", new JsonObject
                {
                    ["status"] = "Open",
                    ["titel"] = "Drucker defekt",
                    ["beschreibung"] = "Drucker im 2. Stock druckt nicht mehr.",
                    ["mitarbeiterId"] = 1,
                }),
                ["DoneMitDaten"] = Beispiel("Ticket mit Status Done, Review- und Done-Datum in UTC", new JsonObject
                {
                    ["status"] = "Done",
                    ["titel"] = "VPN-Zugang einrichten",
                    ["mitarbeiterId"] = 2,
                    ["reviewDatum"] = "2026-11-23T10:15:00Z",
                    ["doneDatum"] = "2026-11-24T08:00:00Z",
                }),
                ["Ungueltig"] = Beispiel("Ungültig: ergibt 400", new JsonObject
                {
                    ["status"] = "Open",
                    ["titel"] = "",
                    ["doneDatum"] = "2026-11-24T08:00:00Z",
                }),
            };
        }

        SetzeBeispiele(operation, "201", "application/json", new()
        {
            ["Erfasst"] = Beispiel("Ticket erfasst, ID vergeben", new JsonObject
            {
                ["id"] = 1,
                ["status"] = "Open",
                ["titel"] = "Drucker defekt",
                ["beschreibung"] = "Drucker im 2. Stock druckt nicht mehr.",
                ["reviewDatum"] = null,
                ["doneDatum"] = null,
                ["mitarbeiterId"] = 1,
            }),
            ["DoneMitDaten"] = Beispiel("Ticket mit Status Done, Daten in UTC", new JsonObject
            {
                ["id"] = 2,
                ["status"] = "Done",
                ["titel"] = "VPN-Zugang einrichten",
                ["beschreibung"] = null,
                ["reviewDatum"] = "2026-11-23T10:15:00Z",
                ["doneDatum"] = "2026-11-24T08:00:00Z",
                ["mitarbeiterId"] = 2,
            }),
        });

        SetzeBeispiele(operation, "400", "application/problem+json", new()
        {
            ["Validierung"] = Beispiel("Meldung pro ungültigem Feld", Problem400(
                "Bitte die markierten Felder korrigieren.",
                new JsonObject
                {
                    ["titel"] = new JsonArray("Titel ist ein Pflichtfeld."),
                    ["mitarbeiterId"] = new JsonArray("Ein Ticket braucht einen Mitarbeiter: mitarbeiterId ist ein Pflichtfeld."),
                    ["doneDatum"] = new JsonArray("doneDatum darf nur gesetzt werden, wenn der Status Done ist. Der Status ist Open."),
                })),
            ["UnbekannterMitarbeiter"] = Beispiel("MS1 kennt die mitarbeiterId nicht", Problem400(
                "Bitte die markierten Felder korrigieren.",
                new JsonObject
                {
                    ["mitarbeiterId"] = new JsonArray("Es gibt keinen Mitarbeiter mit der ID 999."),
                })),
            ["FalschesDatum"] = Beispiel("Datum ohne Zeitzone", Problem400(
                "Bitte die markierten Felder korrigieren.",
                new JsonObject
                {
                    ["reviewDatum"] = new JsonArray("reviewDatum «2026-11-23T10:15:00» hat keine Zeitzone. Erwartet wird ein Zeitpunkt in UTC, z. B. «2026-11-23T10:15:00Z»."),
                })),
            ["FalscherTyp"] = Beispiel("Falscher Datentyp, z. B. \"mitarbeiterId\": \"sieben\"", Problem400(
                "Der Request konnte nicht gelesen werden. Bitte die markierten Felder korrigieren.",
                new JsonObject
                {
                    ["mitarbeiterId"] = new JsonArray("mitarbeiterId muss eine ganze Zahl sein."),
                })),
        });

        SetzeBeispiele(operation, "503", "application/problem+json", new()
        {
            ["Ms1NichtErreichbar"] = Beispiel("MS1 nicht erreichbar", Problem503(
                "Der Mitarbeiter konnte nicht geprüft werden, weil MS1 nicht erreichbar ist. Das Ticket wurde nicht gespeichert. Bitte später erneut versuchen.")),
            ["DatenbankNichtErreichbar"] = Beispiel("Datenbank nicht erreichbar", Problem503(
                "Das Ticket konnte wegen eines Datenbankfehlers nicht gespeichert werden. Bitte später erneut versuchen.")),
        });
    }

    private static JsonObject Problem400(string detail, JsonObject fehler) => new()
    {
        ["type"] = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        ["title"] = "Die Eingaben sind ungültig.",
        ["status"] = 400,
        ["detail"] = detail,
        ["errors"] = fehler,
    };

    private static JsonObject Problem503(string detail) => new()
    {
        ["type"] = "https://tools.ietf.org/html/rfc9110#section-15.6.4",
        ["title"] = "Dienst nicht verfügbar",
        ["status"] = 503,
        ["detail"] = detail,
    };

    private static OpenApiExample Beispiel(string zusammenfassung, JsonNode wert) => new()
    {
        Summary = zusammenfassung,
        Value = wert,
    };

    private static void SetzeBeispiele(
        OpenApiOperation operation,
        string statusCode,
        string mediaType,
        Dictionary<string, IOpenApiExample> beispiele)
    {
        if (operation.Responses?.TryGetValue(statusCode, out var response) == true
            && response.Content?.TryGetValue(mediaType, out var inhalt) == true)
        {
            inhalt.Examples = beispiele;
        }
    }
}
