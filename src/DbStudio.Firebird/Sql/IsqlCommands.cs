using DbStudio.Core.Sql;

namespace DbStudio.Firebird.Sql;

/// <summary>
/// Reconoce las órdenes de isql (el cliente de consola de Firebird) que aparecen en los scripts: no son SQL, así que
/// el servidor no las conoce. Lo que también es SQL de Firebird (SET GENERATOR, SET STATISTICS INDEX, SET TRANSACTION,
/// SET ROLE, SET TIME ZONE…) no se toma como orden de isql. SET TERM lo resuelve <see cref="FirebirdScriptSplitter"/>.
/// </summary>
public static class IsqlCommands
{
    /// <summary>Las de SET … que solo cambian cómo muestra isql los resultados: nombre completo y abreviatura mínima.</summary>
    private static readonly (string Name, int Min)[] DisplaySettings =
    [
        ("ECHO", 4), ("LIST", 4), ("HEADING", 4), ("COUNT", 5), ("STATS", 4), ("PLAN", 4), ("WIDTH", 5),
        ("BLOBDISPLAY", 4), ("WARNINGS", 4), ("WNG", 3), ("ROWCOUNT", 4), ("EXPLAIN", 7), ("SQLDA_DISPLAY", 5),
        ("PER_TABLE_STATS", 7), ("KEEP_TRAN_PARAMS", 9), ("MAXROWS", 7), ("EXEC_PATH_DISPLAY", 9),
        ("LOCAL_TIMEOUT", 7), ("AUTOTERM", 8), ("TERM", 4),
    ];

    /// <summary>La orden de isql de la sentencia, o null si es SQL (va al servidor).</summary>
    public static IsqlCommand? Parse(string statement) => Parse(statement, SqlLexer.Tokenize(FirebirdDialect.Instance, statement).ToList());

    internal static IsqlCommand? Parse(string statement, IReadOnlyList<SqlToken> tokens)
    {
        if (tokens.Count == 0 || tokens[0].Kind != SqlTokenKind.Word) return null;
        var first = tokens[0].Text.ToUpperInvariant();
        // Sin el «;» del final, si vino con él (el separador del script ya lo saca).
        string Rest(int from) => from < tokens.Count ? statement[tokens[from].Start..].Trim().TrimEnd(';').TrimEnd() : "";
        IsqlCommand Make(IsqlKind kind, string name, int argumentFrom) => new(kind, name, Rest(argumentFrom));

        switch (first)
        {
            case "SET":
                return ParseSet(tokens, Rest);
            case "QUIT" or "EXIT" when tokens.Count == 1:
                return Make(IsqlKind.End, first, 1);
            case "SHOW" or "HELP":
                return Make(IsqlKind.Show, first, 1);
            case "SHELL":
                return Make(IsqlKind.Shell, first, 1);
            case "INPUT":
                return Make(IsqlKind.Input, first, 1);
            case "OUTPUT" or "OUT":
                return Make(tokens.Count == 1 ? IsqlKind.OutputOff : IsqlKind.Output, "OUTPUT", 1);
            case "CONNECT":
                return Make(IsqlKind.OtherDatabase, first, 1);
            case "CREATE" when tokens.Count > 1 && (tokens[1].IsWord("DATABASE") || tokens[1].IsWord("SCHEMA")):
                return Make(IsqlKind.OtherDatabase, "CREATE " + tokens[1].Text.ToUpperInvariant(), 2);
            case "DROP" when tokens.Count > 1 && tokens[1].IsWord("DATABASE"):
                return Make(IsqlKind.OtherDatabase, "DROP DATABASE", 2);
            case "EDIT" or "BLOBDUMP" or "BLOBVIEW" or "COPY" or "ADD":
                return Make(IsqlKind.Interactive, first, 1);
            default:
                return null;
        }
    }

    private static IsqlCommand? ParseSet(IReadOnlyList<SqlToken> tokens, Func<int, string> rest)
    {
        if (tokens.Count == 1) return new IsqlCommand(IsqlKind.Display, "SET", "");
        if (tokens[1].Kind != SqlTokenKind.Word) return null;
        var word = tokens[1].Text.ToUpperInvariant();
        var argument = rest(2);
        var onOff = argument.Length == 0 || argument.Equals("ON", StringComparison.OrdinalIgnoreCase) || argument.Equals("OFF", StringComparison.OrdinalIgnoreCase);

        switch (word)
        {
            case "BAIL":
                return new IsqlCommand(IsqlKind.Bail, "SET BAIL", argument);
            case "NAMES":
                return new IsqlCommand(IsqlKind.Names, "SET NAMES", argument);
            case "SQL" when tokens.Count > 2 && tokens[2].IsWord("DIALECT"):
                var dialect = rest(3);
                return new IsqlCommand(dialect == "3" ? IsqlKind.Dialect : IsqlKind.OtherDialect, "SET SQL DIALECT", dialect);
            case "CLIENTLIB":
                return new IsqlCommand(IsqlKind.ClientLib, "SET CLIENTLIB", argument);
            case "PLANONLY":
                return new IsqlCommand(argument.Equals("OFF", StringComparison.OrdinalIgnoreCase) ? IsqlKind.Display : IsqlKind.PlanOnly, "SET PLANONLY", argument);
            // SET TIME ZONE es SQL de Firebird 4; el SET TIME de isql va solo o con ON/OFF.
            case "TIME":
                return onOff ? new IsqlCommand(IsqlKind.Display, "SET TIME", argument) : null;
        }
        if (word.Length >= 4 && "AUTODDL".StartsWith(word, StringComparison.Ordinal))
            return new IsqlCommand(IsqlKind.AutoDdl, "SET AUTODDL", argument);
        // Las abreviaturas de isql («SET STAT», «SET HEAD»); SET STATISTICS INDEX no es prefijo de STATS: va al servidor.
        foreach (var (name, min) in DisplaySettings)
            if (word.Length >= min && name.StartsWith(word, StringComparison.Ordinal))
                return new IsqlCommand(IsqlKind.Display, "SET " + name, argument);
        return null;
    }
}
