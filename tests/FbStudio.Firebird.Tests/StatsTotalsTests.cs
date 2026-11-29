namespace FbStudio.Firebird.Tests;

/// <summary>
/// Totales de la pestaña Estadísticas (D-124): salen de MON$IO_STATS en 64 bits y una falla al leerlos nunca tumba la
/// ejecución. Antes salían de FbDatabaseInfo, que en FirebirdClient 10.3.4 los convierte a Int32: un servidor que ya
/// contó más de 2.147 millones de lecturas daba OverflowException en cada F9.
/// </summary>
[Collection(nameof(FirebirdCollection))]
public class StatsTotalsTests(FirebirdFixture fb)
{
    private const string Sql = "SELECT COUNT(*) FROM TURNOS WHERE OBS LIKE 'z%'";

    [Fact]
    public async Task Los_totales_de_la_conexion_salen_de_MON_IO_STATS()
    {
        await using var s = fb.NewSession();
        var (o, rows) = await FirebirdFixture.RunAsync(s, Sql);
        Assert.Null(o.Error);
        Assert.Single(rows);
        Assert.False(o.ServerStatsMissing);
        Assert.True(o.Fetches > 0, $"fetches: {o.Fetches}");    // leyó 50.000 filas
        Assert.NotNull(o.PageReads);
        Assert.NotNull(o.PageWrites);
        Assert.Contains(o.Reads, r => r.Table == "TURNOS");
    }

    [Fact]
    public async Task Un_contador_de_mas_de_32_bits_da_la_cuenta_exacta()
    {
        await using var s = fb.NewSession();
        // Como un servidor que lleva meses sin reiniciarse: los contadores ya pasaron Int32.MaxValue.
        var calls = 0;
        s.TotalsForTests = () => calls++ == 0
            ? new QuerySession.IoTotals(3_000_000_000, 5_000_000_000, 2_200_000_000)
            : new QuerySession.IoTotals(3_000_000_120, 5_000_000_007, 2_200_000_002);
        var (o, rows) = await FirebirdFixture.RunAsync(s, Sql);
        Assert.Null(o.Error);
        Assert.Single(rows);
        Assert.Equal((120L, 7L, 2L), (o.Fetches, o.PageReads, o.PageWrites));
        Assert.False(o.ServerStatsMissing);
    }

    [Fact]
    public async Task Si_no_se_pueden_leer_los_totales_la_sentencia_corre_igual()
    {
        await using var s = fb.NewSession();
        // La misma excepción que da FirebirdClient al pasar un contador de 64 bits a Int32.
        s.TotalsForTests = () => (QuerySession.IoTotals)Convert.ChangeType(3_000_000_000L, typeof(int));
        var (o, rows) = await FirebirdFixture.RunAsync(s, Sql);
        Assert.Null(o.Error);
        Assert.Single(rows);
        Assert.Null(o.Fetches);
        Assert.True(o.ServerStatsMissing);
        Assert.Contains(o.Reads, r => r.Table == "TURNOS");   // el detalle por tabla se lee aparte

        // La próxima ejecución, con el servidor sano, vuelve a tener totales.
        s.TotalsForTests = null;
        var (again, _) = await FirebirdFixture.RunAsync(s, Sql);
        Assert.True(again.Fetches > 0);
        Assert.False(again.ServerStatsMissing);
    }
}
