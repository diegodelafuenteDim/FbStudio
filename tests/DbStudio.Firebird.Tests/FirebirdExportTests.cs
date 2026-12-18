using DbStudio.Core.Export;
using DbStudio.Core.Results;
using DbStudio.Core.Sql;

namespace DbStudio.Firebird.Tests;

/// <summary>El script de INSERT y los literales con el dialecto de Firebird (COMMIT WORK, x'…').</summary>
[Trait("Category", "NoDatabase")]
public sealed class FirebirdExportTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("fbstudio-export-").FullName;

    private static readonly ColumnInfo[] Columns =
    [
        new(0, "ID", "INTEGER"),
        new(1, "NOMBRE", "VARCHAR"),
        new(2, "IMPORTE", "NUMERIC"),
        new(3, "FECHA", "DATE"),
        new(4, "ALTA", "TIMESTAMP"),
        new(5, "SEXO", "CHAR"),
    ];

    private static readonly object[][] Rows =
    [
        [1, "O'Brien <&> ñandú", 1234.5m, new DateTime(2026, 7, 1), new DateTime(2026, 7, 1, 8, 30, 15), "M   "],
        [2, null!, -0.01m, DBNull.Value, new DateTime(2026, 7, 2, 23, 59, 59, 500), "F"],
        [3, "con\u0001control y  espacios  ", 0m, new DateTime(1900, 3, 1), new DateTime(2026, 1, 1), DBNull.Value],
    ];

    [Fact]
    public void Script_INSERT_con_literales_y_COMMIT_cada_N_filas()
    {
        var path = Path.Combine(_folder, "r.sql");
        Assert.Equal(3, new InsertScriptExporter(Fb, "turnos", commitEvery: 2).Write(path, Columns, Rows));
        var lines = File.ReadAllLines(path).Where(l => !l.StartsWith("--") && l.Length > 0).ToList();

        Assert.Equal([
            "INSERT INTO TURNOS (ID, NOMBRE, IMPORTE, FECHA, ALTA, SEXO) VALUES (1, 'O''Brien <&> ñandú', 1234.5, DATE '2026-07-01', TIMESTAMP '2026-07-01 08:30:15.0000', 'M');",
            "INSERT INTO TURNOS (ID, NOMBRE, IMPORTE, FECHA, ALTA, SEXO) VALUES (2, NULL, -0.01, NULL, TIMESTAMP '2026-07-02 23:59:59.5000', 'F');",
            "COMMIT WORK;",
            "INSERT INTO TURNOS (ID, NOMBRE, IMPORTE, FECHA, ALTA, SEXO) VALUES (3, 'con\u0001control y  espacios  ', 0, DATE '1900-03-01', TIMESTAMP '2026-01-01 00:00:00.0000', NULL);",
            "COMMIT WORK;",
        ], lines);
        Assert.Equal(5, SqlScriptSplitter.Split(Fb, File.ReadAllText(path)).Count);
    }

    [Theory]
    [InlineData(new byte[] { 0xCA, 0xFE }, "x'CAFE'")]
    public void Literales_de_otros_tipos(object value, string expected) => Assert.Equal(expected, Fb.Literal(value, ""));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }
}
