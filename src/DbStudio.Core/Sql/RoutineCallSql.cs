namespace DbStudio.Core.Sql;

/// <summary>
/// «Generar SQL» de un procedimiento o una función desde el árbol: la llamada con un parámetro «:NOMBRE» (F-25) por cada
/// parámetro de entrada, que se piden al ejecutar; los de una UDF, que no tienen nombre, van como «?».
/// </summary>
public static class RoutineCallSql
{
    /// <summary>
    /// La llamada del motor (<see cref="ISqlDialect.ProcedureCall"/>; en Firebird, «SELECT * FROM P(:A, :B)» si es
    /// seleccionable o «EXECUTE PROCEDURE P(:A, :B)»); sin parámetros, sin paréntesis.
    /// </summary>
    public static string Procedure(ISqlDialect dialect, RoutineSignature signature, bool selectable)
    {
        var call = Name(dialect, signature.Name) + Arguments(dialect, signature);
        return dialect.ProcedureCall(call, selectable);
    }

    /// <summary>Un SELECT suelto que llama a la función (<see cref="ISqlDialect.FunctionCall"/>).</summary>
    public static string Function(ISqlDialect dialect, RoutineSignature signature) =>
        dialect.FunctionCall($"{Name(dialect, signature.Name)}({List(dialect, signature)})");

    private static string Arguments(ISqlDialect dialect, RoutineSignature signature) =>
        signature.Parameters.Count == 0 ? "" : $"({List(dialect, signature)})";

    private static string List(ISqlDialect dialect, RoutineSignature signature) =>
        string.Join(", ", signature.Parameters.Select((p, i) => Parameter(dialect, p, i)));

    /// <summary>«PKG.PROC» con comillas en cada parte si hacen falta.</summary>
    private static string Name(ISqlDialect dialect, string name) => string.Join('.', name.Split('.').Select(dialect.Quote));

    /// <summary>«:NOMBRE»; sin nombre, «?» (o «:arg1», «:arg2»… si el motor no toma «?» como parámetro).</summary>
    private static string Parameter(ISqlDialect dialect, RoutineParameter parameter, int index) =>
        parameter.Name.Length > 0 ? TableSql.Parameter(parameter.Name)
        : dialect.QuestionMarkIsParameter ? "?"
        : TableSql.Parameter($"arg{index + 1}");
}
