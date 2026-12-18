namespace DbStudio.Workspace.Tests;

/// <summary>Las consultas propias del monitoreo se corren cada pocos segundos: solo se aceptan de lectura.</summary>
public class MonitorQueryStoreTests
{
    [Theory]
    [InlineData("SELECT * FROM CONEXIONES", true)]
    [InlineData("  select * from transacciones;  ", true)]
    [InlineData("SELECT 1 FROM UNA_FILA; DELETE FROM T", false)]
    [InlineData("DELETE FROM CONEXIONES", false)]
    public void Una_consulta_propia_es_un_solo_SELECT(string sql, bool accepted) =>
        Assert.Equal(accepted, MonitorQueryStore.IsSingleSelect(Neutral, sql));
}
