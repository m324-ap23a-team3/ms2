using Ms2.Api.Data;

namespace Ms2.Api.Tests.Fakes;

/// <summary>
/// Ersetzt die Datenbankprüfung des Health-Checks in den Tests. Mit <see cref="Erreichbar"/>
/// lässt sich ein Ausfall der Datenbank simulieren.
/// </summary>
public class FakeDatenbankStatus : IDatenbankStatus
{
    /// <summary>Ob die «Datenbank» erreichbar ist. Standard: ja.</summary>
    public bool Erreichbar { get; set; } = true;

    public Task<bool> IstErreichbarAsync(CancellationToken cancellationToken = default) => Task.FromResult(Erreichbar);
}
