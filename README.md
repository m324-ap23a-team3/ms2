# ms2 – Verwaltung von Tickets

Teil von **M324 Projekt 4: Ticketsystem**. Team-Repo: [m324-ap23a-team3/team](https://github.com/m324-ap23a-team3/team)

- Stack: C# / ASP.NET Core Web API (.NET 10), EF Core mit MariaDB (Pomelo), Tests mit xUnit
- Pipeline: `.github/workflows/ci.yml` ruft das Template [`service.yml`](https://github.com/m324-ap23a-team3/infra/blob/main/.github/workflows/service.yml) aus infra auf. Bei jedem Pull Request und auf `main`: Lint, Build, Unit Tests mit Coverage, Integrations- und Systemtests mit Newman, Testreport in der Zusammenfassung des Laufs. Bei Merge auf `main` zusätzlich Release `vX.Y.Z` und Image `ghcr.io/m324-ap23a-team3/ms2:X.Y.Z`. Aufbau und Varianten: [team/docs/CI.md](https://github.com/m324-ap23a-team3/team/blob/main/docs/CI.md)
- Rechte: Team `devops` (alle Mitglieder, Maintain). `main` ist geschützt: Pull Request mit 1 Approval und grünem Check `ci / test`

## Lokal

Voraussetzungen: .NET 10 SDK, Docker.

```bash
docker compose up -d                  # lokale MariaDB auf Port 3307
dotnet run --project src/Ms2.Api      # wendet Migrationen beim Start an (Development)
dotnet test                           # Unit Tests, braucht keine Datenbank
dotnet format --verify-no-changes     # Lint wie in der Pipeline, korrigieren mit: dotnet format
./integrationstest.sh                 # Integrations-, System- und Postman-Tests mit Docker (siehe unten)
```

Health-Check: `GET /health` prüft auch die Datenbank (`200` mit `"datenbank": "ok"`, sonst `503` mit `"datenbank": "nicht erreichbar"`, Prüfung auf 3 Sekunden begrenzt). `GET /health/live` prüft nur, ob der Prozess läuft.

## API

OpenAPI-Beschreibung mit Beispielen (auch für die Fehlerfälle): **[docs/openapi.json](docs/openapi.json)**. Die laufende App liefert sie unter `GET /openapi/v1.json`.

| Endpunkt | Beschreibung |
|---|---|
| `POST /api/tickets` | US3: Ticket erfassen. `status` (`Open`, `InProgress`, `Review`, `Done`), `titel` und `mitarbeiterId` sind Pflicht, `beschreibung` ist optional. `reviewDatum` und `doneDatum` sind optional, als ISO 8601 in UTC (z. B. `2026-11-23T10:15:00Z`): `reviewDatum` nur bei Status `Review` oder `Done`, `doneDatum` nur bei `Done`. `201` mit dem Ticket, `400` mit einer Meldung pro Feld, `503` wenn MS1 oder die Datenbank nicht erreichbar ist |

```bash
curl -X POST localhost:5217/api/tickets -H 'Content-Type: application/json'   -d '{"status":"Open","titel":"Drucker defekt","beschreibung":"2. Stock","mitarbeiterId":1}'
```

Fehler kommen als ProblemDetails (RFC 9457). `docs/openapi.json` nach Änderungen an den Endpunkten neu erzeugen: App starten, dann `curl localhost:5217/openapi/v1.json > docs/openapi.json`. Die Beispiele stehen in `src/Ms2.Api/OpenApi/TicketBeispiele.cs`.

## Anbindung an MS1

Der Mitarbeiter eines Tickets wird über den US2-Endpunkt von MS1 geprüft (`GET /api/mitarbeiter`), nie über dessen Datenbank. Implementiert in `src/Ms2.Api/Clients/Ms1MitarbeiterClient.cs` (typisierter `HttpClient` hinter `IMitarbeiterClient`).

| | |
|---|---|
| Basis-URL | Konfiguration `Ms1:BasisUrl`, lokal `http://localhost:5181` in `appsettings.Development.json` (Port von `dotnet run` in ms1), sonst Umgebungsvariable `Ms1__BasisUrl`, z. B. `http://ms1:8080` im Container-Netz |
| Timeout | 5 Sekunden |
| MS1 kennt die ID nicht | `400` mit Meldung bei `mitarbeiterId` |
| MS1 nicht erreichbar, Timeout, Fehlerstatus oder unlesbare Antwort | `503` mit Meldung, das Ticket wird nicht gespeichert |
| `Ms1:BasisUrl` fehlt | App startet trotzdem, `POST /api/tickets` antwortet mit `503` und nennt die fehlende Einstellung |

## Lokal zusammen mit MS1

Ein Befehl startet MS1, MS2 und beide Datenbanken in Docker (ms2#7). Voraussetzungen: Docker, ms1 geklont neben ms2 (`../ms1`, sonst `MS1_PFAD` setzen). MS1 wird aus dem ms1-Repo gebaut, weil das Image in `ghcr.io` privat ist.

```bash
docker compose -f docker-compose.lokal.yml up -d --build --wait   # erster Lauf ca. 1–2 Minuten
docker compose -f docker-compose.lokal.yml down                   # stoppen, Daten bleiben
docker compose -f docker-compose.lokal.yml down -v                # stoppen und Daten löschen
```

| Dienst | Adresse |
|---|---|
| MS1 | `http://localhost:5181` (`MS1_PORT`) |
| MS2 | `http://localhost:5217` (`MS2_PORT`) |

Die Datenbanken sind nur im Container-Netz erreichbar, die Entwicklungs-DBs (3306, 3307) können daneben laufen. MS1 und MS2 belegen die Ports von `dotnet run`: nicht gleichzeitig mit einem per `dotnet run` gestarteten MS1/MS2 betreiben oder die Ports umstellen.

US3 Ende-zu-Ende ausprobieren:

```bash
curl -X POST localhost:5181/api/mitarbeiter -H 'Content-Type: application/json'   -d '{"vorname":"Max","nachname":"Muster","beitrittsdatum":"15.05.2021","skilllevel":4}'
curl -X POST localhost:5217/api/tickets -H 'Content-Type: application/json'   -d '{"status":"Open","titel":"Drucker defekt","mitarbeiterId":1}'   # 201
curl -X POST localhost:5217/api/tickets -H 'Content-Type: application/json'   -d '{"status":"Open","titel":"Drucker defekt","mitarbeiterId":999}' # 400, MS1 kennt die ID nicht
```

Ohne Docker für die APIs: in ms1 `docker compose up -d` und `dotnet run --project src/Ms1.Api`, dann in ms2 wie unter «Lokal».

## Integrationstests MS2 → MS1

Prüfen US3 gegen das echte MS1 statt gegen den Fake (ms2#14). Eigenes Projekt `tests/Ms2.Api.IntegrationTests`, getrennt von den Unit Tests und nicht in `Ms2.slnx`: `dotnet test` im Root braucht weiterhin weder DB noch MS1.

Voraussetzungen: .NET 10 SDK, Docker, Bash (unter Windows Git Bash), ms1 geklont neben ms2 (`../ms1`, sonst `MS1_PFAD` setzen).

```bash
./integrationstest.sh
```

Das Skript startet mit `docker-compose.integration.yml` MS1 (aus `../ms1` gebaut, fehlt es, wird es geklont) mit eigener MariaDB, eine MariaDB für MS2 und MS2 als Container. Es führt die Integrationstests aus, danach die Postman-Collection `tests/postman/ms2.postman_collection.json` mit Newman (Systemtest MS2 → MS1, ms2#9, team#46: Health, US3 mit gültigem und unbekanntem Mitarbeiter, unbekannter Status, leeres Objekt), und räumt danach wieder ab. Die Resultate landen in `TestResults/`. Die Pipeline führt das Skript bei jedem Pull Request aus. Der erste Lauf dauert wegen Image-Download und Build rund 1–2 Minuten, die Tests selbst wenige Sekunden.

| Test | Erwartung |
|---|---|
| Ticket mit gültigem Mitarbeiter | Mitarbeiter über `POST /api/mitarbeiter` in MS1 anlegen, Ticket dafür erfassen: `201`, Ticket in der DB von MS2 gespeichert |
| Ticket mit unbekanntem Mitarbeiter | ID, die MS1 nicht kennt: `400` mit Meldung bei `mitarbeiterId`, nichts gespeichert |
| MS1 nicht erreichbar | MS2 zeigt auf einen Port ohne Dienst: `503` mit Meldung «… weil MS1 nicht erreichbar ist …», nichts gespeichert |

MS2 läuft in den Tests im Speicher (`WebApplicationFactory`) mit dem echten `Ms1MitarbeiterClient` und der echten DB, ohne Fakes.

| Variable | Standard | Zweck |
|---|---|---|
| `MS1_PFAD` | `../ms1` | Pfad zum ms1-Repo für den Build von MS1 |
| `MS1_URL` | `http://localhost:18081` | Adresse von MS1 für die Tests (z. B. in der Pipeline, ms2#9) |
| `MS2_DB` | `Server=localhost;Port=13307;…` | Connection-String der Test-DB von MS2 |
| `INTEGRATION_BEHALTEN` | `0` | `1` lässt die Container nach dem Lauf stehen |

Weitere Argumente gehen an `dotnet test`, z. B. `./integrationstest.sh --filter Name~Unbekannt`. Läuft die Umgebung nicht, schlagen die Tests nach 90 Sekunden mit einem Hinweis fehl, statt übersprungen zu werden.

## Architektur

Endpoints → `TicketService` → `ITicketRepository` (EF Core/MariaDB) und `IMitarbeiterClient` (MS1). Die Tests ersetzen beide durch Fakes und laufen ohne Datenbank und ohne MS1.

## Datenbank

| | |
|---|---|
| DB | MariaDB 11.4, eigene Instanz nur für MS2 (`docker-compose.yml`). Host-Port 3307, damit sie neben der DB von MS1 (3306) läuft |
| Tabelle | `Tickets`: `Id` (auto), `Status` (Text: `Open`, `InProgress`, `Review`, `Done`; Check-Constraint), `Titel` (max. 200), `Beschreibung` (optional), `ReviewDatum` und `DoneDatum` (UTC, optional), `MitarbeiterId` |
| Mitarbeiter | `MitarbeiterId` ist die ID aus MS1, ohne Fremdschlüssel. MS2 greift nie auf die DB von MS1 zu, geprüft wird über dessen Endpunkt (ms2#3) |
| Connection-String | nur über Konfiguration: `ConnectionStrings:Ms2Db` (lokal in `appsettings.Development.json`, sonst Umgebungsvariable `ConnectionStrings__Ms2Db`) |
| Migrationen | `src/Ms2.Api/Data/Migrations`. Beim Start angewendet, wenn `Datenbank:MigrationBeimStart=true` |

Neue Migration erstellen:

```bash
dotnet tool restore
dotnet ef migrations add <Name> --project src/Ms2.Api --output-dir Data/Migrations
```

Das Passwort in `docker-compose.yml` und `appsettings.Development.json` gilt nur für die lokale Entwicklungs-DB. Eigene Werte lassen sich über eine `.env`-Datei (`MS2_DB_PASSWORT`, `MS2_DB_ROOT_PASSWORT`, `MS2_DB_PORT`) setzen; die Datei ist in `.gitignore`. Wer den Port ändert, passt auch den Connection-String an.
