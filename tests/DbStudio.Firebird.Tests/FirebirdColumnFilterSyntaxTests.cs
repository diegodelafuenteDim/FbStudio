using System.Collections.Immutable;
using DbStudio.Core.Data;
using DbStudio.Core.Metadata;
using DbStudio.Core.Results;

namespace DbStudio.Firebird.Tests;

/// <summary>Los filtros de columna de la pestaña Datos como SQL de Firebird (CONTAINING, ROWS).</summary>
[Trait("Category", "NoDatabase")]
public class FirebirdColumnFilterSyntaxTests
{
    private static string Sql(string text, string type, out List<object?> values)
    {
        var parameters = new List<SqlParameterValue>();
        var sql = FilterSql.ToSql(ColumnFilter.Parse(text, new ColumnInfo(0, "C", type))!.Condition!, new DbColumn("C", type, false, false, null, null), parameters, Fb);
        values = parameters.Select(p => p.Value).ToList();
        return sql;
    }

    [Fact]
    public void En_el_servidor_lo_mismo_como_SQL()
    {
        Assert.Equal("C BETWEEN @f0 AND @f1", Sql("10..20", "NUMERIC", out var v));
        Assert.Equal([10m, 20m], v);
        Assert.Equal("C IN (@f0, @f1, @f2)", Sql("1;5;9", "INTEGER", out v));
        Assert.Equal([1m, 5m, 9m], v);
        Assert.Equal("(UPPER(C) = UPPER(@f0) OR UPPER(C) = UPPER(@f1) OR C IS NULL)", Sql("=CAJA;PCIA;null", "VARCHAR(10)", out v));
        Assert.Equal("(C CONTAINING @f0 OR C CONTAINING @f1)", Sql("perez;gomez", "VARCHAR(60)", out _));
        Assert.Equal("(C IS NULL OR NOT (C CONTAINING @f0))", Sql("!art", "VARCHAR(60)", out v));
        Assert.Equal(["art"], v);
        Assert.Equal("C < @f0", Sql("<=2026-07-05", "TIMESTAMP", out v));
        Assert.Equal([new DateTime(2026, 7, 6)], v);
        Assert.Equal("C >= @f0", Sql(">2026-07-05", "TIMESTAMP", out v));
        Assert.Equal([new DateTime(2026, 7, 6)], v);
        Assert.Equal("C <= @f0", Sql("<=2026-07-05", "DATE", out v));
        Assert.Equal("(C < @f0 OR C >= @f1)", Sql("<>2026-07-05", "TIMESTAMP", out _));
        Assert.Equal("(C >= @f0 AND C < @f1)", Sql("2026-07-01..2026-07-05", "TIMESTAMP", out v));
        Assert.Equal([new DateTime(2026, 7, 1), new DateTime(2026, 7, 6)], v);
        Assert.Equal("(C >= @f0 AND C < @f1)", Sql("este mes", "DATE", out v));
        Assert.Equal(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1), v[0]);
        Assert.Equal("C BETWEEN @f0 AND @f1", Sql("08:00..12:30", "TIME", out v));
        Assert.Equal([new TimeSpan(8, 0, 0), new TimeSpan(12, 30, 0)], v);
        Assert.Equal("C = TRUE", Sql("si", "BOOLEAN", out _));
    }

    [Fact]
    public void La_pagina_de_Datos_lleva_los_filtros_nuevos()
    {
        DbColumn[] columns = [new("ID", "INTEGER", true, true, null, null), new("FECHA", "TIMESTAMP", false, false, null, null)];
        var q = new TableQuery("TURNOS", columns, false, Fb)
        {
            Filters = ImmutableDictionary<int, ColumnFilter>.Empty
                .Add(0, ColumnFilter.Parse("1;2;3", new ColumnInfo(0, "ID", "INTEGER"))!)
                .Add(1, ColumnFilter.Parse("2026-07-01..2026-07-31", new ColumnInfo(1, "FECHA", "TIMESTAMP"))!),
        };
        Assert.Contains("WHERE ID IN (@f0, @f1, @f2)\n  AND (FECHA >= @f3 AND FECHA < @f4)", q.Page(0, 10).Sql);
        // Los valores de una columna, sin su propio filtro; con fecha y hora, por día.
        Assert.Equal("SELECT FIRST 500 CAST(FECHA AS DATE), COUNT(*) FROM TURNOS\nWHERE ID IN (@f0, @f1, @f2)\nGROUP BY 1\nORDER BY 2 DESC, 1", q.Distinct(1, 500).Sql);
    }
}
