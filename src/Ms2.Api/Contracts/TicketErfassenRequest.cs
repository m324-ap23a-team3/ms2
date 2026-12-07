namespace Ms2.Api.Contracts;

/// <summary>
/// Request-Body für <c>POST /api/tickets</c> (US3).
/// Alle Felder sind nullable, damit fehlende Felder im Service mit einer verständlichen Meldung
/// pro Feld abgelehnt werden statt mit einem allgemeinen JSON-Fehler.
/// </summary>
/// <param name="Status">Pflicht: <c>Open</c>, <c>InProgress</c> (auch «In Progress»), <c>Review</c> oder <c>Done</c>.</param>
/// <param name="Titel">Pflicht, höchstens 200 Zeichen.</param>
/// <param name="Beschreibung">Beschreibungstext, optional.</param>
/// <param name="MitarbeiterId">Pflicht: ID eines Mitarbeiters aus MS1.</param>
/// <param name="ReviewDatum">
/// Optional: Zeitpunkt in UTC, an dem das Ticket auf Review gesetzt wurde, als ISO 8601 (z. B. «2026-11-23T10:15:00Z»).
/// Nur erlaubt bei Status <c>Review</c> oder <c>Done</c>. Als Text, damit ein ungültiger Wert eine Meldung beim Feld ergibt.
/// </param>
/// <param name="DoneDatum">Optional: Zeitpunkt in UTC, an dem das Ticket auf Done gesetzt wurde. Nur erlaubt bei Status <c>Done</c>.</param>
public record TicketErfassenRequest(
    string? Status,
    string? Titel,
    string? Beschreibung,
    int? MitarbeiterId,
    string? ReviewDatum = null,
    string? DoneDatum = null);
