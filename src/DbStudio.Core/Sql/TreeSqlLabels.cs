namespace DbStudio.Core.Sql;

/// <summary>
/// Cómo se llaman en el menú del árbol las sentencias que el motor arma con su sintaxis (Generar SQL). Son SQL, no
/// textos traducibles: en Firebird, «SELECT FIRST 100 *», «UPDATE OR INSERT», «SELECT … FROM» su tabla de sistema de
/// una fila, «SELECT * FROM …» y «EXECUTE PROCEDURE …».
/// </summary>
/// <param name="SelectFirst100">Las primeras 100 filas de una tabla o vista (<see cref="ISqlDialect.SelectFirst"/>).</param>
/// <param name="Upsert">Insertar o actualizar por la clave (<see cref="ISqlDialect.Upsert"/>).</param>
/// <param name="FunctionCall">Llamar a una función (<see cref="ISqlDialect.FunctionCall"/>).</param>
/// <param name="ProcedureSelect">Leer lo que devuelve un procedimiento; null si los procedimientos del motor no devuelven filas.</param>
/// <param name="ProcedureExecute">Ejecutar un procedimiento (<see cref="ISqlDialect.ProcedureCall"/>).</param>
public sealed record TreeSqlLabels(string SelectFirst100, string Upsert, string FunctionCall, string? ProcedureSelect, string ProcedureExecute);
