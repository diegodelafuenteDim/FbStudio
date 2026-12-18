namespace DbStudio.Firebird.Sql;

/// <summary>Las palabras clave de Firebird que usan el autocompletado y el formateador.</summary>
internal static class FirebirdKeywords
{
    /// <summary>Las que ofrece el autocompletado, en este orden.</summary>
    public static readonly string[] Completion =
    [
        "SELECT", "FIRST", "SKIP", "DISTINCT", "FROM", "WHERE", "AND", "OR", "NOT", "IN", "EXISTS", "BETWEEN", "LIKE",
        "CONTAINING", "STARTING", "WITH", "IS", "NULL", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "ON", "GROUP",
        "BY", "HAVING", "ORDER", "ASC", "DESC", "ROWS", "TO", "UNION", "ALL", "AS", "CASE", "WHEN", "THEN", "ELSE", "END",
        "CAST", "COALESCE", "COUNT", "SUM", "MIN", "MAX", "AVG", "EXTRACT", "CURRENT_DATE", "CURRENT_TIMESTAMP",
        "INSERT", "INTO", "VALUES", "UPDATE", "SET", "DELETE", "MERGE", "USING", "MATCHED", "RETURNING", "PLAN",
        "EXECUTE", "PROCEDURE", "BLOCK", "COMMIT", "ROLLBACK",
        "RECURSIVE", "GEN_ID", "NEXT", "VALUE", "FOR", "IIF", "NULLIF", "DATEADD", "DATEDIFF", "SUBSTRING", "TRIM", "UPPER",
        "LOWER", "LIST", "EXCEPTION", "FUNCTION", "PACKAGE", "SEQUENCE", "GENERATOR",
    ];

    public static readonly HashSet<string> CompletionSet = new(Completion, StringComparer.OrdinalIgnoreCase);

    // Palabras que se pasan a mayúsculas: las de SQL de Firebird 3 y sus funciones.
    public static readonly HashSet<string> Formatter = new(StringComparer.OrdinalIgnoreCase)
    {
        "ADD", "ALL", "ALTER", "AND", "ANY", "AS", "ASC", "ASCENDING", "AT", "AVG", "BEGIN", "BETWEEN", "BIGINT", "BLOB", "BLOCK",
        "BOOLEAN", "BOTH", "BY", "CASE", "CAST", "CHAR", "CHARACTER", "COLLATE", "COMMIT", "CONTAINING", "COUNT", "CROSS",
        "CURRENT", "CURRENT_CONNECTION", "CURRENT_DATE", "CURRENT_ROLE", "CURRENT_TIME", "CURRENT_TIMESTAMP",
        "CURRENT_TRANSACTION", "CURRENT_USER", "DATE", "DAY", "DECIMAL", "DEFAULT", "DELETE", "DESC", "DESCENDING", "DISTINCT",
        "DOUBLE", "ELSE", "END", "ESCAPE", "EXECUTE", "EXISTS", "EXTRACT", "FALSE", "FETCH", "FIRST", "FLOAT", "FOR", "FROM",
        "FULL", "GROUP", "HAVING", "HOUR", "IN", "INNER", "INSERT", "INTEGER", "INTO", "IS", "JOIN", "LAST", "LEADING", "LEFT",
        "LIKE", "LOCK", "MATCHED", "MATCHING", "MAX", "MERGE", "MIN", "MINUTE", "MONTH", "NATURAL", "NEXT", "NOT", "NULL",
        "NULLS", "NUMERIC", "OF", "OFFSET", "ON", "ONLY", "OR", "ORDER", "OUTER", "OVER", "PARTITION", "PLAN", "PRECISION",
        "PROCEDURE", "RECURSIVE", "RETURNING", "RIGHT", "ROW", "ROWS", "SECOND", "SELECT", "SET", "SIMILAR", "SINGULAR", "SKIP",
        "SMALLINT", "SOME", "STARTING", "SUM", "THEN", "TIME", "TIMESTAMP", "TO", "TRAILING", "TRUE", "UNION", "UNKNOWN",
        "UPDATE", "USING", "VALUES", "VARCHAR", "WEEK", "WEEKDAY", "WHEN", "WHERE", "WITH", "YEAR", "YEARDAY",
        "ABS", "ASCII_CHAR", "ASCII_VAL", "BIT_LENGTH", "CEIL", "CEILING", "CHAR_LENGTH", "CHARACTER_LENGTH", "COALESCE",
        "DATEADD", "DATEDIFF", "DECODE", "DENSE_RANK", "FLOOR", "GEN_ID", "GEN_UUID", "HASH", "IIF", "LAG", "LEAD", "LIST",
        "LOWER", "LPAD", "MAXVALUE", "MINVALUE", "MOD", "NULLIF", "OCTET_LENGTH", "OVERLAY", "PLACING", "POSITION", "POWER",
        "RAND", "RANK", "REPLACE", "REVERSE", "ROUND", "ROW_NUMBER", "RPAD", "SIGN", "SQRT", "SUBSTRING", "TRIM", "TRUNC",
        "UPPER", "UUID_TO_CHAR", "CHAR_TO_UUID", "RDB$GET_CONTEXT", "RDB$SET_CONTEXT", "RDB$DB_KEY",
        // PSQL
        "SUSPEND", "EXIT", "EXCEPTION", "LEAVE", "CONTINUE", "DECLARE", "VARIABLE", "CURSOR", "OPEN", "CLOSE", "RETURN",
        "POST_EVENT", "STATEMENT", "IF", "WHILE", "DO", "AUTONOMOUS", "TRANSACTION", "NEW", "OLD", "INSERTING", "UPDATING",
        "DELETING", "ROW_COUNT", "SQLCODE", "GDSCODE", "SQLSTATE", "RETURNING_VALUES",
    };

    /// <summary>Después de «GEN_ID(», «SEQUENCE», «GENERATOR» o «NEXT VALUE FOR» va el nombre de un generador.</summary>
    public static bool ExpectsSequenceName(string before)
    {
        var previous = PreviousWord(before, before.Length);
        return before.EndsWith("GEN_ID(", StringComparison.OrdinalIgnoreCase) || previous is "SEQUENCE" or "GENERATOR"
               || (previous == "FOR" && PreviousWord(before, before.Length - 3) == "VALUE");
    }

    /// <summary>La palabra que termina antes de <paramref name="start"/> (pasando los espacios), en mayúsculas.</summary>
    private static string? PreviousWord(string text, int start)
    {
        var i = start - 1;
        while (i >= 0 && char.IsWhiteSpace(text[i])) i--;
        var end = i + 1;
        while (i >= 0 && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '$')) i--;
        return end > i + 1 ? text[(i + 1)..end].ToUpperInvariant() : null;
    }
}
