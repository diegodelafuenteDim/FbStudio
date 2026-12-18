using System.Text;

namespace DbStudio.Core.Sql;

/// <summary>
/// Los ejemplos de SQL de la interfaz común («FECHA &gt;= '2026-10-01' AND ESTADO = 1», «TABLA»): los nombres van como
/// los guarda el motor (en Firebird, en mayúsculas; en PostgreSQL, en minúsculas). Las palabras reservadas, los textos,
/// los números y los nombres entre comillas quedan como están.
/// </summary>
public static class SqlExample
{
    public static string WithStoredNames(ISqlDialect dialect, string sql)
    {
        var sb = new StringBuilder(sql.Length);
        var at = 0;
        foreach (var t in SqlLexer.Tokenize(dialect, sql))
        {
            if (t.Kind != SqlTokenKind.Word || dialect.IsReserved(t.Text)) continue;
            sb.Append(sql, at, t.Start - at).Append(dialect.StoredName(t.Text));
            at = t.End;
        }
        return sb.Append(sql, at, sql.Length - at).ToString();
    }
}
