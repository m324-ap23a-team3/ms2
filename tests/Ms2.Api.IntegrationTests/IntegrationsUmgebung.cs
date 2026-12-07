using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using MySqlConnector;

namespace Ms2.Api.IntegrationTests;

/// <summary>
/// Die laufende Umgebung aus <c>docker-compose.integration.yml</c>: MS1 mit eigener DB und die DB von MS2.
/// Adressen kommen aus Umgebungsvariablen (für die Pipeline, ms2#9), sonst gelten die Ports aus der Compose-Datei.
/// Beim Start wird gewartet, bis MS1 und die DB von MS2 antworten. Läuft die Umgebung nicht,
/// schlagen alle Tests mit einem Hinweis fehl, statt still übersprungen zu werden.
/// </summary>
public sealed class IntegrationsUmgebung : IAsyncLifetime
{
    /// <summary>Basis-URL des echten MS1 (Umgebungsvariable <c>MS1_URL</c>).</summary>
    public string Ms1Url { get; } =
        Environment.GetEnvironmentVariable("MS1_URL") ?? "http://localhost:18081";

    /// <summary>Connection-String der DB von MS2 (Umgebungsvariable <c>MS2_DB</c>).</summary>
    public string Ms2Datenbank { get; } =
        Environment.GetEnvironmentVariable("MS2_DB") ?? "Server=localhost;Port=13307;Database=ms2;User=ms2;Password=ms2-integration";

    /// <summary>MS2 im Speicher, verbunden mit dem echten MS1 und der echten DB von MS2.</summary>
    public Ms2Factory Ms2 { get; private set; } = null!;

    /// <summary>Direkter Zugriff auf MS1, um Testdaten anzulegen.</summary>
    public HttpClient Ms1 { get; private set; } = null!;

    private static readonly TimeSpan Wartezeit = TimeSpan.FromSeconds(90);

    public async Task InitializeAsync()
    {
        Ms1 = new HttpClient { BaseAddress = new Uri(Ms1Url.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(5) };

        await WarteBisBereitAsync("MS1", Ms1Url, async () =>
            (await Ms1.GetAsync("health")).IsSuccessStatusCode);

        await WarteBisBereitAsync("DB von MS2", "Port aus MS2_DB", async () =>
        {
            await using var verbindung = new MySqlConnection(Ms2Datenbank);
            await verbindung.OpenAsync();
            return true;
        });

        Ms2 = new Ms2Factory(Ms1Url, Ms2Datenbank);
        // Startet MS2 einmal, damit die Migrationen vor dem ersten Test angewendet sind
        Ms2.CreateClient().Dispose();
    }

    public async Task DisposeAsync()
    {
        Ms1.Dispose();
        if (Ms2 is not null)
        {
            await Ms2.DisposeAsync();
        }
    }

    /// <summary>Legt über US1 von MS1 einen Mitarbeiter an und gibt seine ID zurück.</summary>
    public async Task<int> ErfasseMitarbeiterInMs1Async(string vorname)
    {
        var response = await Ms1.PostAsJsonAsync("api/mitarbeiter", new
        {
            vorname,
            nachname = "Integrationstest",
            beitrittsdatum = "15.05.2021",
            skilllevel = 3,
        });
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"MS1 hat den Mitarbeiter nicht angelegt: {(int)response.StatusCode} {body}");

        return JsonDocument.Parse(body).RootElement.GetProperty("id").GetInt32();
    }

    /// <summary>Höchste Mitarbeiter-ID, die MS1 aktuell kennt (0, wenn keine).</summary>
    public async Task<int> HoechsteMitarbeiterIdInMs1Async()
    {
        using var liste = JsonDocument.Parse(await Ms1.GetStringAsync("api/mitarbeiter"));
        return liste.RootElement.GetProperty("mitarbeiter").EnumerateArray()
            .Select(m => m.GetProperty("id").GetInt32())
            .DefaultIfEmpty(0)
            .Max();
    }

    private static async Task WarteBisBereitAsync(string name, string adresse, Func<Task<bool>> pruefung)
    {
        var uhr = Stopwatch.StartNew();
        Exception? letzterFehler = null;

        while (uhr.Elapsed < Wartezeit)
        {
            try
            {
                if (await pruefung())
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                letzterFehler = ex;
            }

            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        throw new InvalidOperationException(
            $"{name} ist nach {Wartezeit.TotalSeconds:0} s nicht bereit ({adresse}). " +
            "Integrationstests mit ./integrationstest.sh starten, das die Umgebung hochfährt (siehe README).",
            letzterFehler);
    }
}

/// <summary>
/// MS2 im Speicher mit dem echten <c>Ms1MitarbeiterClient</c> und der echten DB, ohne Fakes.
/// Mit einer nicht erreichbaren MS1-URL lässt sich ein Ausfall von MS1 nachstellen.
/// </summary>
public sealed class Ms2Factory(string ms1Url, string ms2Datenbank) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Ms1:BasisUrl", ms1Url);
        builder.UseSetting("ConnectionStrings:Ms2Db", ms2Datenbank);
        builder.UseSetting("Datenbank:MigrationBeimStart", "true");
    }
}

[CollectionDefinition(Name)]
public sealed class IntegrationsCollection : ICollectionFixture<IntegrationsUmgebung>
{
    /// <summary>Alle Integrationstests teilen eine Umgebung und laufen nacheinander.</summary>
    public const string Name = "Integration MS2 -> MS1";
}
