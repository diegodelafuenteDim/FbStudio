using System.Globalization;
using System.Text;
using DbStudio.Core.Sql;

namespace DbStudio.Core.Tests;

/// <summary>
/// Un dialecto de prueba que no es de ningún motor: SQL estándar, lo más simple posible. Con él se prueban las piezas
/// comunes sin depender de Firebird ni de PostgreSQL, así las pruebas de la base viajan con cualquiera de los dos
/// productos. Lo propio de cada motor (sus palabras, su separador de scripts, sus formas de escribir) se prueba en el
/// proyecto de pruebas de ese motor, con su dialecto.
/// </summary>
/// <remarks>
/// Elecciones: nombres sin comillas en mayúsculas (como dice el estándar), solo letras, números y «_»; sin schemas; sin
/// columna de lugar físico; «?» como parámetro; FETCH FIRST y OFFSET para las páginas; CALL para los procedimientos;
/// MERGE para insertar o actualizar; el script se parte por cada «;» fuera de textos, comentarios y paréntesis.
/// </remarks>
internal sealed class NeutralDialect : ISqlDialect
{
    public static NeutralDialect Instance { get; } = new();

    private NeutralDialect()
    {
    }

    // Palabras reservadas en el estándar que también reservan Firebird y PostgreSQL: las de todos los días.
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "ALL", "AND", "ANY", "AS", "BETWEEN", "BOTH", "BY", "CASE", "CAST", "CHECK", "COLLATE", "COLUMN", "CONSTRAINT",
        "CREATE", "CROSS", "CURRENT_DATE", "CURRENT_TIME", "CURRENT_TIMESTAMP", "CURRENT_USER", "DEFAULT", "DISTINCT", "ELSE",
        "END", "FALSE", "FETCH", "FOR", "FOREIGN", "FROM", "FULL", "GRANT", "GROUP", "HAVING", "IN", "INNER", "INTO", "IS",
        "JOIN", "LEADING", "LEFT", "LIKE", "NATURAL", "NOT", "NULL", "OFFSET", "ON", "ONLY", "OR", "ORDER", "OUTER",
        "PRIMARY", "REFERENCES", "RIGHT", "SELECT", "SOME", "TABLE", "THEN", "TO", "TRAILING", "TRUE", "UNION", "UNIQUE",
        "USER", "USING", "WHEN", "WHERE", "WITH",
    };

    private static readonly string[] Completion =
    [
        "SELECT", "DISTINCT", "FROM", "WHERE", "AND", "OR", "NOT", "IN", "EXISTS", "BETWEEN", "LIKE", "WITH", "IS", "NULL",
        "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "ON", "GROUP", "BY", "HAVING", "ORDER", "ASC", "DESC", "OFFSET",
        "FETCH", "FIRST", "NEXT", "ROWS", "ONLY", "UNION", "ALL", "AS", "CASE", "WHEN", "THEN", "ELSE", "END", "CAST",
        "COALESCE", "NULLIF", "COUNT", "SUM", "MIN", "MAX", "AVG", "EXTRACT", "CURRENT_DATE", "CURRENT_TIMESTAMP", "INSERT",
        "INTO", "VALUES", "UPDATE", "SET", "DELETE", "MERGE", "USING", "MATCHED", "CALL", "COMMIT", "ROLLBACK", "RECURSIVE",
        "VALUE", "FOR", "SUBSTRING", "TRIM", "UPPER", "LOWER", "POSITION", "FUNCTION", "PROCEDURE", "SEQUENCE",
    ];

    private static readonly HashSet<string> CompletionSet = new(Completion, StringComparer.OrdinalIgnoreCase);

    // Las palabras del estándar y sus funciones: el formateador las pasa a mayúsculas.
    private static readonly HashSet<string> Keywords = new(Completion.Concat(Reserved).Concat(
    [
        "ADD", "ALTER", "ASC", "ASCENDING", "AT", "BEGIN", "BIGINT", "BOOLEAN", "CHAR", "CHARACTER", "CURRENT", "DATE", "DAY",
        "DECIMAL", "DESCENDING", "DOUBLE", "DROP", "ESCAPE", "EXCEPT", "FLOAT", "HOUR", "INTEGER", "INTERSECT", "INTERVAL",
        "KEY", "LAST", "LATERAL", "MINUTE", "MONTH", "NULLS", "NUMERIC", "OF", "OVER", "PARTITION", "PRECISION", "REAL",
        "ROW", "SECOND", "SIMILAR", "SMALLINT", "TIME", "TIMESTAMP", "UNKNOWN", "VARCHAR", "VARYING", "VIEW", "WINDOW",
        "YEAR", "ZONE", "ABS", "CEILING", "CHAR_LENGTH", "CHARACTER_LENGTH", "DENSE_RANK", "FLOOR", "LAG", "LEAD", "MOD",
        "OCTET_LENGTH", "OVERLAY", "PLACING", "POWER", "RANK", "ROW_NUMBER", "SQRT",
    ]), StringComparer.OrdinalIgnoreCase);

    public bool NeedsQuotes(string name) =>
        name.Length == 0
        || !char.IsAsciiLetterUpper(name[0])
        || !name.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_')
        || Reserved.Contains(name);

    public string Quote(string name) => NeedsQuotes(name) ? "\"" + name.Replace("\"", "\"\"") + "\"" : name;

    public string StoredName(string unquoted) => unquoted.ToUpperInvariant();

    public bool IsReserved(string word) => Reserved.Contains(word.ToUpperInvariant());

    /// <summary>Los literales del estándar: DATE '…', TIME '…', TIMESTAMP '…', X'…' para binarios, TRUE y FALSE.</summary>
    public string Literal(object? value, string dataTypeName) => value switch
    {
        null or DBNull => "NULL",
        string s => SqlIdentifier.Literal(dataTypeName == "CHAR" ? s.TrimEnd() : s),
        bool b => b ? "TRUE" : "FALSE",
        DateTime d when dataTypeName == "DATE" => "DATE '" + d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "'",
        DateTime d when dataTypeName == "TIME" => "TIME '" + d.ToString("HH:mm:ss.ffff", CultureInfo.InvariantCulture) + "'",
        DateTime d => "TIMESTAMP '" + d.ToString("yyyy-MM-dd HH:mm:ss.ffff", CultureInfo.InvariantCulture) + "'",
        TimeSpan t => "TIME '" + t.ToString(@"hh\:mm\:ss\.ffff", CultureInfo.InvariantCulture) + "'",
        TimeOnly t => "TIME '" + t.ToString("HH:mm:ss.ffff", CultureInfo.InvariantCulture) + "'",
        byte[] bytes => "X'" + Convert.ToHexString(bytes) + "'",
        double d when double.IsNaN(d) || double.IsInfinity(d) => "NULL",
        float f when float.IsNaN(f) || float.IsInfinity(f) => "NULL",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => SqlIdentifier.Literal(value.ToString() ?? ""),
    };

    public string CommitStatement => "COMMIT";

    public int MaxInListValues => 1_000;

    /// <summary>El estándar admite nombres de hasta 128 caracteres.</summary>
    public int MaxNameLength => 128;

    public string SelectFirst(int count, string selectList, string rest) => $"SELECT {selectList}{rest}\nFETCH FIRST {count} ROWS ONLY";

    public string PageClause(int? offset, int count) =>
        offset is { } o and > 0 ? $"OFFSET {o} ROWS FETCH NEXT {count} ROWS ONLY" : $"FETCH FIRST {count} ROWS ONLY";

    public string? RowIdColumn => null;

    public string Contains(string expression, string value) => $"POSITION(UPPER({value}) IN UPPER({expression})) > 0";

    public string PositionalParameter(int number) => "?";

    public bool QuestionMarkIsParameter => true;

    public bool HasSchemas => false;

    public string? DataTabType(string declaredType) => declaredType;

    public string AsText(string expression) => $"CAST({expression} AS VARCHAR(8000))";

    public IReadOnlyList<SqlTemplate> Templates { get; } =
    [
        new("sel", "SELECT * FROM", "SELECT *\nFROM ${cursor}"),
        new("selc", "SELECT COUNT(*) FROM", "SELECT COUNT(*)\nFROM ${cursor}"),
        new("selw", "SELECT * FROM … WHERE", "SELECT *\nFROM ${cursor}\nWHERE "),
        new("ins", "INSERT INTO … VALUES", "INSERT INTO ${cursor} ()\nVALUES ()"),
        new("upd", "UPDATE … SET … WHERE", "UPDATE ${cursor}\nSET \nWHERE "),
        new("del", "DELETE FROM … WHERE", "DELETE FROM ${cursor}\nWHERE "),
        new("tab", "CREATE TABLE", "CREATE TABLE ${cursor} (\n  ID INTEGER NOT NULL,\n  CONSTRAINT PK_ PRIMARY KEY (ID))"),
    ];

    public int AlternativeStringEnd(string sql, int start) => -1;

    /// <summary>Corta en cada «;» que no está en un texto, un comentario ni entre paréntesis; el «;» no queda en la sentencia.</summary>
    public IReadOnlyList<StatementSpan> SplitScript(string sql)
    {
        var result = new List<StatementSpan>();
        var start = 0;
        var depth = 0;
        var tokens = 0;
        foreach (var t in SqlLexer.Tokenize(this, sql))
        {
            if (t.Kind == SqlTokenKind.Symbol && t.Text == ";" && depth == 0)
            {
                if (tokens > 0) Add(result, sql, start, t.Start);
                start = t.End;
                tokens = 0;
                continue;
            }
            if (t.Kind == SqlTokenKind.Symbol && t.Text == "(") depth++;
            else if (t.Kind == SqlTokenKind.Symbol && t.Text == ")" && depth > 0) depth--;
            tokens++;
        }
        if (tokens > 0) Add(result, sql, start, sql.Length);
        return result;
    }

    private static void Add(List<StatementSpan> result, string sql, int from, int to)
    {
        var text = sql[from..to];
        var trimmed = text.Trim();
        if (trimmed.Length > 0) result.Add(new StatementSpan(from + (text.Length - text.TrimStart().Length), trimmed.Length, trimmed));
    }

    public IsqlCommand? ParseClientCommand(string statement, IReadOnlyList<SqlToken> tokens) => null;

    public StatementInfo? ClassifyOwnStatement(IReadOnlyList<SqlToken> tokens) => null;

    /// <summary>«NEXT VALUE FOR secuencia», la forma del estándar.</summary>
    public bool ChangesSequences(IReadOnlyList<SqlToken> tokens)
    {
        for (var i = 0; i + 2 < tokens.Count; i++)
            if (tokens[i].IsWord("NEXT") && tokens[i + 1].IsWord("VALUE") && tokens[i + 2].IsWord("FOR")) return true;
        return false;
    }

    public bool IsAnonymousBlock(StatementInfo statement) => false;

    public string? FormatRoutine(string statement, SqlFormatOptions options) => null;

    public IReadOnlyList<string> CompletionKeywords => Completion;

    public bool IsCompletionKeyword(string word) => CompletionSet.Contains(word);

    public bool IsKeyword(string word) => Keywords.Contains(word);

    public bool ExpectsSequenceName(string textBefore)
    {
        var words = textBefore.TrimEnd().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length >= 3 && words[^3].Equals("NEXT", StringComparison.OrdinalIgnoreCase)
               && words[^2].Equals("VALUE", StringComparison.OrdinalIgnoreCase) && words[^1].Equals("FOR", StringComparison.OrdinalIgnoreCase);
    }

    public string ProcedureCall(string call, bool selectable) => selectable ? $"SELECT *\nFROM {call}" : $"CALL {call}";

    public string FunctionCall(string call) => $"VALUES ({call})";

    /// <summary>MERGE con los valores como tabla de una fila: actualiza las columnas que no son de la clave o inserta.</summary>
    public string Upsert(string table, string columns, string values, string key)
    {
        var keys = SplitList(key);
        var all = SplitList(columns);
        var set = all.Where(c => !keys.Contains(c)).ToList();
        var sb = new StringBuilder();
        sb.Append($"MERGE INTO {table} T\nUSING (VALUES ({values})) AS S ({columns})\nON ");
        sb.Append(string.Join(" AND ", keys.Select(k => $"T.{k} = S.{k}")));
        if (set.Count > 0) sb.Append("\nWHEN MATCHED THEN UPDATE SET ").Append(string.Join(", ", set.Select(c => $"{c} = S.{c}")));
        sb.Append($"\nWHEN NOT MATCHED THEN INSERT ({columns}) VALUES (").Append(string.Join(", ", all.Select(c => $"S.{c}"))).Append(')');
        return sb.ToString();
    }

    /// <summary>«A, "B c",\n    D» → A, "B c", D (las comas entre comillas dobles no separan).</summary>
    private static List<string> SplitList(string list)
    {
        var items = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        foreach (var c in list)
        {
            if (c == '"') quoted = !quoted;
            if (c == ',' && !quoted)
            {
                if (current.ToString().Trim() is { Length: > 0 } item) items.Add(item);
                current.Clear();
                continue;
            }
            current.Append(c);
        }
        if (current.ToString().Trim() is { Length: > 0 } last) items.Add(last);
        return items;
    }

    public TreeSqlLabels TreeSqlLabels { get; } = new("SELECT * … FETCH FIRST 100", "MERGE", "VALUES (…)", "SELECT * FROM …", "CALL …");

    public SqlErrorPosition? ErrorPosition(string? message) => null;

    public IReadOnlyList<string> FullScans(string? plan) => [];

    public long? LockingTransaction(string? error) => null;
}
