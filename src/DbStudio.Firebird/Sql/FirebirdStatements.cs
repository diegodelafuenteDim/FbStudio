using System.Globalization;
using DbStudio.Core.Sql;

namespace DbStudio.Firebird.Sql;

/// <summary>
/// Lo que el clasificador común (<see cref="StatementClassifier"/>) le pregunta a Firebird: las sentencias propias
/// (UPDATE OR INSERT, EXECUTE PROCEDURE y EXECUTE BLOCK, SET GENERATOR, SET STATISTICS, RECREATE, DECLARE) y si mueve
/// un generador.
/// </summary>
internal static class FirebirdStatements
{
    public static StatementInfo? ClassifyOwn(IReadOnlyList<SqlToken> tokens)
    {
        var first = tokens[0].Text.ToUpperInvariant();
        var second = tokens.Count > 1 ? tokens[1].Text.ToUpperInvariant() : "";
        return first switch
        {
            "UPDATE" when second == "OR" => new StatementInfo(StatementKind.Dml, "UPDATE OR INSERT", false),
            "EXECUTE" => new StatementInfo(StatementKind.Execute, $"EXECUTE {second}".Trim(), second == "BLOCK" && BlockHasUnfilteredDml(tokens)),
            "SET" when second is "GENERATOR" or "STATISTICS" => new StatementInfo(StatementKind.Ddl, $"SET {second}", false),
            "RECREATE" or "DECLARE" => new StatementInfo(StatementKind.Ddl, first, false),
            _ => null,
        };
    }

    /// <summary>Un UPDATE o DELETE dentro del bloque que no tiene WHERE (hasta su «;»).</summary>
    private static bool BlockHasUnfilteredDml(IReadOnlyList<SqlToken> tokens)
    {
        for (var i = 1; i < tokens.Count; i++)
        {
            if (!(tokens[i].IsWord("UPDATE") || tokens[i].IsWord("DELETE"))) continue;
            var previous = tokens[i - 1];
            var startsStatement = previous.Kind == SqlTokenKind.Symbol && previous.Text == ";"
                                  || previous.IsWord("BEGIN") || previous.IsWord("DO") || previous.IsWord("THEN") || previous.IsWord("ELSE");
            if (!startsStatement || (tokens[i].IsWord("UPDATE") && i + 1 < tokens.Count && tokens[i + 1].IsWord("OR"))) continue;
            var depth = 0;
            var where = false;
            for (var j = i + 1; j < tokens.Count; j++)
            {
                var t = tokens[j];
                if (t.Kind == SqlTokenKind.Symbol && t.Text == "(") depth++;
                else if (t.Kind == SqlTokenKind.Symbol && t.Text == ")") depth--;
                else if (t.Kind == SqlTokenKind.Symbol && t.Text == ";" && depth <= 0) break;
                else if (depth == 0 && t.IsWord("WHERE")) where = true;
            }
            if (!where) return true;
        }
        return false;
    }

    /// <summary>NEXT VALUE FOR, o GEN_ID(generador, paso) con un paso que no es 0.</summary>
    public static bool ChangesSequences(IReadOnlyList<SqlToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (i + 2 < tokens.Count && tokens[i].IsWord("NEXT") && tokens[i + 1].IsWord("VALUE") && tokens[i + 2].IsWord("FOR")) return true;
            if (!tokens[i].IsWord("GEN_ID") || i + 1 >= tokens.Count || tokens[i + 1].Text != "(") continue;
            // El paso: lo que va después de la primera coma y antes del paréntesis que cierra.
            var depth = 0;
            var step = new List<SqlToken>();
            var afterComma = false;
            for (var j = i + 1; j < tokens.Count; j++)
            {
                var t = tokens[j];
                if (t.Text == "(") depth++;
                else if (t.Text == ")" && --depth == 0) break;
                else if (depth == 1 && t.Text == "," && !afterComma) afterComma = true;
                else if (afterComma) step.Add(t);
            }
            if (!(step.Count == 1 && step[0].Kind == SqlTokenKind.Number && decimal.TryParse(step[0].Text,
                    NumberStyles.Number, CultureInfo.InvariantCulture, out var n) && n == 0))
                return true;
        }
        return false;
    }
}
