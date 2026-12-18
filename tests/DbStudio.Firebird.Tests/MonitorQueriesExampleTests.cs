using DbStudio.Workspace;

namespace DbStudio.Firebird.Tests;

/// <summary>Las consultas de monitoreo de ejemplo de FbStudio (docs/examples/monitor-queries.json) se pueden importar.</summary>
[Trait("Category", "NoDatabase")]
public sealed class MonitorQueriesExampleTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "fbstudio-ws-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void El_archivo_de_consultas_de_ejemplo_se_puede_importar()
    {
        var store = new MonitorQueryStore(_folder, Fb);
        Assert.Equal(2, store.Import(Path.Combine(AppContext.BaseDirectory, "monitor-queries.json"))); // docs/examples, copiado al compilar
        Assert.Equal(["Connections (example)", "Open transactions (example)"], store.Load().Select(q => q.Name));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
