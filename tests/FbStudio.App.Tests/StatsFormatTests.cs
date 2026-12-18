using DbStudio.Core.Results;
using DbStudio.Ui.ViewModels;

namespace FbStudio.App.Tests;

/// <summary>La pestaña Estadísticas con totales de más de 32 bits y sin las estadísticas del servidor (D-124).</summary>
public class StatsFormatTests
{
    [Fact]
    public void Con_totales_de_mas_de_32_bits()
    {
        var text = EditorTabViewModel.FormatStats(new QueryOutcome { RowsFetched = 1, Fetches = 3_000_000_120, PageReads = 7, PageWrites = 2 });
        Assert.Contains("fetches: 3.000.000.120 · lecturas de página: 7 · escrituras: 2", text);
        Assert.DoesNotContain("⚠", text);
    }

    [Fact]
    public void Sin_las_estadisticas_del_servidor_lo_dice_y_no_inventa_ceros()
    {
        var text = EditorTabViewModel.FormatStats(new QueryOutcome { RowsFetched = 1, ServerStatsMissing = true });
        Assert.Contains("Filas leídas: 1 · afectadas: - · fetches, lecturas de página y escrituras: sin datos", text);
        Assert.Contains("⚠ No se pudieron leer las estadísticas del servidor (tablas de monitoreo); la sentencia corrió igual.", text);
        Assert.Contains("(sin datos)", text);                        // el detalle por tabla
        Assert.DoesNotContain("fetches: 0", text);
    }

    [Fact]
    public void Las_lecturas_por_tabla_salen_siempre_salvo_que_el_motor_no_las_mida()
    {
        var reads = EditorTabViewModel.FormatStats(new QueryOutcome { RowsFetched = 2, Reads = [new TableReads("TURNOS", 0, 2)] });
        var lines = reads.Split(Environment.NewLine);
        Assert.Equal(["", "Lecturas por tabla (MON$TABLE_STATS):"], lines[^4..^2]);
        Assert.StartsWith("  TURNOS ", lines[^2]);
        Assert.EndsWith("⚠ lectura secuencial (sin índice)", lines[^2]);
        var none = EditorTabViewModel.FormatStats(new QueryOutcome { RowsFetched = 2 });   // Firebird sin datos de MON$
        Assert.EndsWith("Lecturas por tabla (MON$TABLE_STATS):" + Environment.NewLine + "  (sin datos)" + Environment.NewLine, none);

        // Un motor que no las mide (PostgreSQL): ni el título ni el renglón en blanco.
        var unmeasured = EditorTabViewModel.FormatStats(new QueryOutcome { RowsFetched = 2, MeasuresTableReads = false });
        Assert.DoesNotContain("Lecturas por tabla", unmeasured);
        Assert.EndsWith("afectadas: -" + Environment.NewLine, unmeasured.Replace(" · fetches, lecturas de página y escrituras: sin datos", ""));
    }

    [Fact]
    public void Un_COMMIT_no_mide_y_no_avisa()
    {
        var text = EditorTabViewModel.FormatStats(new QueryOutcome());
        Assert.Contains("sin datos", text);
        Assert.DoesNotContain("⚠", text);
    }
}
