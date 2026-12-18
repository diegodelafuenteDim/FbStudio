namespace DbStudio.Core.Sql;

public readonly record struct StatementSpan(int Start, int Length, string Text);

/// <summary>
/// Parte un texto en sentencias con las reglas del motor (<see cref="ISqlDialect.SplitScript"/>: en Firebird, el
/// terminador, SET TERM y los cuerpos PSQL) y busca la sentencia donde está el cursor.
/// </summary>
public static class SqlScriptSplitter
{
    public static IReadOnlyList<StatementSpan> Split(ISqlDialect dialect, string sql) => dialect.SplitScript(sql);

    /// <summary>La sentencia que contiene al cursor (o la anterior más cercana si el cursor quedó entre sentencias).</summary>
    public static StatementSpan? AtCaret(ISqlDialect dialect, string sql, int caret)
    {
        var all = Split(dialect, sql);
        if (all.Count == 0) return null;
        foreach (var s in all)
            if (caret >= s.Start && caret <= s.Start + s.Length + 1) return s;
        return all.LastOrDefault(s => s.Start <= caret) is { Length: > 0 } before ? before : all[0];
    }
}
