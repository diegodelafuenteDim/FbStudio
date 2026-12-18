using System.Collections.Immutable;
using System.Globalization;
using DbStudio.Core.Data;
using DbStudio.Core.Metadata;
using DbStudio.Core.Results;

namespace DbStudio.Firebird.Tests;

/// <summary>Las páginas y los filtros de la pestaña Datos como SQL de Firebird (ROWS, RDB$DB_KEY, CONTAINING).</summary>
[Trait("Category", "NoDatabase")]
public class FirebirdTableDataTests
{
    private static readonly DbColumn[] Turnos =
    [
        new("ID", "INTEGER", true, true, null, null),
        new("FECHA", "TIMESTAMP", false, false, null, null),
        new("PACIENTE", "VARCHAR(60)", false, false, null, null),
        new("IMPORTE", "NUMERIC(12,2)", false, false, "D_IMPORTE", null),
        new("DIA", "DATE", false, false, null, null),
        new("TOTAL", "BIGINT", false, false, null, null, IsComputed: true),
        new("OBS", "BLOB SUB_TYPE TEXT", false, false, null, null),
    ];

    private static ColumnFilter Filter(string text, string type) => ColumnFilter.Parse(text, new ColumnInfo(0, "X", type))!;

    [Fact]
    public void La_pagina_siguiente_se_pide_despues_de_la_ultima_fila_si_el_orden_lo_permite()
    {
        object?[] last = [499, new DateTime(2026, 1, 1), "PACIENTE 499", 4.99m, null, 9L, "obs"];
        var q = new TableQuery("TURNOS", Turnos, IsView: false, Fb);
        var next = q.Page(500, 500, last);
        Assert.Equal("SELECT ID, FECHA, PACIENTE, IMPORTE, DIA, TOTAL, OBS\nFROM TURNOS\nWHERE (ID > @s0)\nORDER BY ID\nROWS 500", next.Sql);
        Assert.Equal([499], next.Parameters.Select(p => p.Value));

        // Con filtro: la condición de la clave va primero y el filtro se respeta.
        var filtered = (q with { Filters = ImmutableDictionary<int, ColumnFilter>.Empty.Add(2, Filter("pérez", "VARCHAR(60)")) }).Page(500, 500, last);
        Assert.Contains("WHERE (ID > @s0)\n  AND PACIENTE CONTAINING @f1", filtered.Sql);

        // Ordenada por una columna sin NULL (descendente) y desempatada por la clave.
        DbColumn[] notNullDate = [Turnos[0], Turnos[1] with { NotNull = true }, .. Turnos[2..]];
        var byDate = new TableQuery("TURNOS", notNullDate, false, Fb) { SortColumn = 1, SortDirection = SortDirection.Descending }.Page(500, 500, last);
        Assert.Contains("WHERE ((FECHA < @s0) OR (FECHA = @s1 AND ID > @s2))\nORDER BY FECHA DESC, ID\nROWS 500", byDate.Sql);

        // Por la clave descendente: «menor que la última».
        Assert.Contains("WHERE (ID < @s0)\nORDER BY ID DESC", (q with { SortColumn = 0, SortDirection = SortDirection.Descending }).Page(500, 500, last).Sql);

        // Una columna que admite NULL, o una tabla sin clave: como antes, con ROWS (un NULL no se compara con «mayor que»).
        Assert.EndsWith("ROWS 501 TO 1000", (q with { SortColumn = 2, SortDirection = SortDirection.Ascending }).Page(500, 500, last).Sql);
        DbColumn[] noKey = [.. Turnos.Select(c => c with { IsPrimaryKey = false })];
        Assert.EndsWith("ROWS 501 TO 1000", new TableQuery("LOG", noKey, false, Fb).Page(500, 500, last).Sql);
    }

    [Fact]
    public void Pagina_ordenada_por_la_clave_primaria_y_con_ROWS()
    {
        var page = new TableQuery("TURNOS", Turnos, IsView: false, Fb).Page(500, 500);
        Assert.Equal("SELECT ID, FECHA, PACIENTE, IMPORTE, DIA, TOTAL, OBS\nFROM TURNOS\nORDER BY ID\nROWS 501 TO 1000", page.Sql);
        Assert.Empty(page.Parameters);
    }

    [Fact]
    public void Orden_elegido_mas_la_clave_para_que_las_paginas_no_se_pisen()
    {
        var q = new TableQuery("TURNOS", Turnos, false, Fb) { SortColumn = 2, SortDirection = SortDirection.Descending };
        Assert.Contains("ORDER BY PACIENTE DESC, ID", q.Page(0, 10).Sql);
        // Sin clave: por RDB$DB_KEY en las tablas; las vistas, sin orden.
        DbColumn[] sinClave = [new("A", "INTEGER", false, false, null, null)];
        Assert.Contains("ORDER BY RDB$DB_KEY", new TableQuery("T", sinClave, false, Fb).Page(0, 10).Sql);
        Assert.DoesNotContain("ORDER BY", new TableQuery("V", sinClave, true, Fb).Page(0, 10).Sql);
    }

    [Fact]
    public void Texto_simple_es_CONTAINING_y_el_guion_bajo_vale_literal()
    {
        var parameters = new List<SqlParameterValue>();
        Assert.Equal("PACIENTE CONTAINING @f0", FilterSql.ToSql(Filter("gonz", "VARCHAR").Condition!, Turnos[2], parameters, Fb));
        Assert.Equal("UPPER(PACIENTE) LIKE UPPER(@f1) ESCAPE '\\'", FilterSql.ToSql(Filter("A_B*", "VARCHAR").Condition!, Turnos[2], parameters, Fb));
        Assert.Equal(["gonz", "A\\_B%"], parameters.Select(p => p.Value));
        // Un filtro con error no se manda al servidor.
        Assert.Null(Filter(">abc", "INTEGER").Condition);
    }
}
