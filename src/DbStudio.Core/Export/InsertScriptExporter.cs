using System.Text;
using DbStudio.Core.Results;
using DbStudio.Core.Sql;

namespace DbStudio.Core.Export;

/// <summary>
/// Script de INSERT (uno por fila, COMMIT cada <paramref name="commitEvery"/> filas), escrito en streaming, con el SQL
/// del motor: se puede ejecutar en FbStudio o en otra herramienta del motor (isql en Firebird).
/// </summary>
/// <param name="table">Tabla destino tal como la escribe el usuario: sin comillas, como la guarda el motor.</param>
public sealed class InsertScriptExporter(ISqlDialect dialect, string table, int commitEvery = 1_000) : IResultExporter
{
    public string Name => Resources.CoreStrings.InsertScriptName;
    public string Extension => "sql";

    public string Table { get; } = RowScript.QuoteTable(dialect, table);

    public long Write(string path, IReadOnlyList<ColumnInfo> columns, IEnumerable<object[]> rows)
    {
        using var w = new StreamWriter(path, false, new UTF8Encoding(true), 1 << 16);
        w.Write("-- " + string.Format(Resources.CoreStrings.InsertScriptHeader, DateTime.Now) + "\n");
        w.Write("-- " + string.Format(Resources.CoreStrings.InsertScriptTarget, Table, columns.Count, commitEvery) + "\n\n");
        var prefix = $"INSERT INTO {Table} ({string.Join(", ", columns.Select(c => dialect.Quote(c.Name)))}) VALUES (";
        var commit = dialect.CommitStatement + ";\n";
        long count = 0;
        foreach (var row in rows)
        {
            w.Write(prefix);
            for (var i = 0; i < columns.Count; i++)
            {
                if (i > 0) w.Write(", ");
                w.Write(dialect.Literal(row[columns[i].Ordinal], columns[i].DataTypeName));
            }
            w.Write(");\n");
            count++;
            if (commitEvery > 0 && count % commitEvery == 0) w.Write(commit);
        }
        if (commitEvery <= 0 || count % commitEvery != 0 || count == 0) w.Write(commit);
        return count;
    }
}
