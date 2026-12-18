using System.Globalization;
using DbStudio.Core.Resources;
using DbStudio.Core.Sql;

namespace DbStudio.Firebird.Sql;

/// <summary>El SQL de Firebird 3 a 5: lo que el código común le pide al dialecto (<see cref="ISqlDialect"/>).</summary>
public sealed class FirebirdDialect : ISqlDialect
{
    public static FirebirdDialect Instance { get; } = new();

    private FirebirdDialect()
    {
    }

    public bool NeedsQuotes(string name) => FirebirdNames.NeedsQuotes(name);

    public string Quote(string name) => FirebirdNames.Quote(name);

    public string StoredName(string unquoted) => unquoted.ToUpperInvariant();

    public bool IsReserved(string word) => FirebirdNames.IsReserved(word);

    /// <summary>Literales de Firebird: fechas como DATE '…' o TIMESTAMP '…', blobs como x'…', booleanos TRUE y FALSE.</summary>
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
        byte[] bytes => "x'" + Convert.ToHexString(bytes) + "'",
        double d when double.IsNaN(d) || double.IsInfinity(d) => "NULL",
        float f when float.IsNaN(f) || float.IsInfinity(f) => "NULL",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => SqlIdentifier.Literal(value.ToString() ?? ""),
    };

    public string CommitStatement => "COMMIT WORK";

    /// <summary>Firebird acepta hasta 1.500 valores por IN.</summary>
    public int MaxInListValues => 1_500;

    /// <summary>Firebird 3 admite nombres de hasta 31 bytes; con letras, números y «_» es lo mismo que 31 caracteres.</summary>
    public int MaxNameLength => 31;

    public string SelectFirst(int count, string selectList, string rest) => $"SELECT FIRST {count} {selectList}{rest}";

    /// <summary>«ROWS n» o «ROWS desde TO hasta» (las filas se cuentan desde 1).</summary>
    public string PageClause(int? offset, int count) => offset is { } o ? $"ROWS {o + 1} TO {o + count}" : $"ROWS {count}";

    /// <summary>RDB$DB_KEY: el orden físico, estable mientras nadie inserte.</summary>
    public string? RowIdColumn => "RDB$DB_KEY";

    /// <summary>CONTAINING: sin distinguir mayúsculas; los acentos, según la collation de la columna.</summary>
    public string Contains(string expression, string value) => $"{expression} CONTAINING {value}";

    /// <summary>Firebird solo entiende «?».</summary>
    public string PositionalParameter(int number) => "?";

    public bool QuestionMarkIsParameter => true;

    /// <summary>Firebird 3 a 5 no tiene schemas.</summary>
    public bool HasSchemas => false;

    /// <summary>La pestaña Datos ya entiende los tipos de Firebird tal como los informa el explorador.</summary>
    public string? DataTabType(string declaredType) => declaredType;

    /// <summary>No se usa con Firebird (ninguna columna queda como solo texto); va por las dudas.</summary>
    public string AsText(string expression) => $"CAST({expression} AS VARCHAR(8191))";

    /// <summary>Las de fábrica: consultas de todos los días y los esqueletos de PSQL de Firebird.</summary>
    public IReadOnlyList<SqlTemplate> Templates => _templates ??=
    [
        new("sel", "SELECT * FROM", "SELECT *\nFROM ${cursor}"),
        new("self", "SELECT FIRST 100 * FROM", "SELECT FIRST 100 *\nFROM ${cursor}"),
        new("selc", "SELECT COUNT(*) FROM", "SELECT COUNT(*)\nFROM ${cursor}"),
        new("selw", "SELECT * FROM … WHERE", "SELECT *\nFROM ${cursor}\nWHERE "),
        new("ins", "INSERT INTO … VALUES", "INSERT INTO ${cursor} ()\nVALUES ()"),
        new("upd", "UPDATE … SET … WHERE", "UPDATE ${cursor}\nSET \nWHERE "),
        new("del", "DELETE FROM … WHERE", "DELETE FROM ${cursor}\nWHERE "),
        new("uoi", "UPDATE OR INSERT … MATCHING", "UPDATE OR INSERT INTO ${cursor} ()\nVALUES ()\nMATCHING ()"),
        new("gen", CoreStrings.TemplateGeneratorValue, "SELECT GEN_ID(${cursor}, 0)\nFROM RDB$DATABASE"),
        new("eb", "EXECUTE BLOCK", "EXECUTE BLOCK\nRETURNS (RESULTADO VARCHAR(100))\nAS\nDECLARE VARIABLE I INTEGER;\nBEGIN\n  ${cursor}\n  SUSPEND;\nEND"),
        new("proc", "CREATE OR ALTER PROCEDURE", "CREATE OR ALTER PROCEDURE ${cursor} (\n  P INTEGER)\nRETURNS (\n  R INTEGER)\nAS\nBEGIN\n  \n  SUSPEND;\nEND"),
        new("func", "CREATE OR ALTER FUNCTION", "CREATE OR ALTER FUNCTION ${cursor} (\n  P INTEGER)\nRETURNS INTEGER\nAS\nBEGIN\n  RETURN P;\nEND"),
        new("trg", "CREATE OR ALTER TRIGGER", "CREATE OR ALTER TRIGGER ${cursor} FOR TABLA\nACTIVE BEFORE INSERT OR UPDATE POSITION 0\nAS\nBEGIN\n  \nEND"),
        new("tab", "CREATE TABLE", "CREATE TABLE ${cursor} (\n  ID INTEGER NOT NULL,\n  CONSTRAINT PK_ PRIMARY KEY (ID))"),
    ];

    // Se arman la primera vez que se piden (como antes SqlTemplates.Defaults): el nombre de «gen» sale en el idioma elegido.
    private IReadOnlyList<SqlTemplate>? _templates;

    /// <summary>q'…' con cualquier delimitador; los pares ( ) [ ] { } &lt; &gt; cierran con el otro.</summary>
    public int AlternativeStringEnd(string sql, int start)
    {
        if (sql[start] is not ('q' or 'Q') || start + 1 >= sql.Length || sql[start + 1] != '\'' || start + 2 >= sql.Length) return -1;
        var close = sql[start + 2] switch { '(' => ')', '[' => ']', '{' => '}', '<' => '>', var d => d };
        var end = sql.IndexOf(close + "'", start + 3, StringComparison.Ordinal);
        return end < 0 ? sql.Length : end + 2;
    }

    public IReadOnlyList<StatementSpan> SplitScript(string sql) => FirebirdScriptSplitter.Split(sql);

    public IsqlCommand? ParseClientCommand(string statement, IReadOnlyList<SqlToken> tokens) => IsqlCommands.Parse(statement, tokens);

    public StatementInfo? ClassifyOwnStatement(IReadOnlyList<SqlToken> tokens) => FirebirdStatements.ClassifyOwn(tokens);

    public bool ChangesSequences(IReadOnlyList<SqlToken> tokens) => FirebirdStatements.ChangesSequences(tokens);

    public bool IsAnonymousBlock(StatementInfo statement) =>
        statement.Kind == StatementKind.Execute && statement.Keyword.Contains("BLOCK", StringComparison.OrdinalIgnoreCase);

    public string? FormatRoutine(string statement, SqlFormatOptions options) => PsqlFormatter.Format(statement, options);

    public IReadOnlyList<string> CompletionKeywords => FirebirdKeywords.Completion;

    public bool IsCompletionKeyword(string word) => FirebirdKeywords.CompletionSet.Contains(word);

    public bool IsKeyword(string word) => FirebirdKeywords.Formatter.Contains(word);

    public bool ExpectsSequenceName(string textBefore) => FirebirdKeywords.ExpectsSequenceName(textBefore);

    public string ProcedureCall(string call, bool selectable) => selectable ? $"SELECT *\nFROM {call}" : $"EXECUTE PROCEDURE {call}";

    public string FunctionCall(string call) => $"SELECT {call}\nFROM RDB$DATABASE";

    public string Upsert(string table, string columns, string values, string key) =>
        $"UPDATE OR INSERT INTO {table} ({columns})\nVALUES ({values})\nMATCHING ({key})";

    public TreeSqlLabels TreeSqlLabels { get; } =
        new("SELECT FIRST 100 *", "UPDATE OR INSERT", "SELECT … FROM RDB$DATABASE", "SELECT * FROM …", "EXECUTE PROCEDURE …");

    public SqlErrorPosition? ErrorPosition(string? message) => FirebirdErrorPosition.Parse(message)?.ToCommon();

    public IReadOnlyList<string> FullScans(string? plan) => PlanAnalyzer.FullScans(plan);

    public long? LockingTransaction(string? error) => PlanAnalyzer.LockingTransaction(error);
}
