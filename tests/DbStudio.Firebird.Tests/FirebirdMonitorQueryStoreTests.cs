
using DbStudio.Workspace;

namespace DbStudio.Firebird.Tests;

/// <summary>Las consultas propias del monitoreo con sentencias de Firebird que no son un solo SELECT: GEN_ID y EXECUTE BLOCK.</summary>
[Trait("Category", "NoDatabase")]
public class FirebirdMonitorQueryStoreTests
{
    [Theory]
    [InlineData("SELECT GEN_ID(G, 1) FROM RDB$DATABASE", false)]
    [InlineData("EXECUTE BLOCK AS BEGIN END", false)]
    public void Una_consulta_propia_es_un_solo_SELECT(string sql, bool accepted) =>
        Assert.Equal(accepted, MonitorQueryStore.IsSingleSelect(Fb, sql));
}
