using DbStudio.Core.Sql;

namespace DbStudio.Core.Engine;

/// <param name="Script">
/// Modo script (sin grilla, para scripts largos): no pide el plan ni las lecturas por tabla (son varias idas y vueltas
/// al servidor por sentencia) y las filas de un SELECT solo se cuentan, no se mandan a la grilla.
/// </param>
/// <param name="Parameters">Los valores de los «?» de la sentencia, en orden (null = NULL); ver <see cref="SqlParameters"/>.</param>
/// <param name="InScript">
/// Es parte de un script (con grilla o sin ella): no se aplica el autocommit, así un script corre igual en los tres
/// entornos, con sus propios COMMIT (D-120).
/// </param>
public sealed record ExecuteOptions(int MaxRows = 10_000, int BatchSize = 500, int FetchSize = 200, bool Script = false,
    IReadOnlyList<object?>? Parameters = null, bool InScript = false);

/// <summary>Qué deshizo <see cref="IQuerySession.UndoScriptAsync"/> al cortarse un script por un error (D-120).</summary>
public enum ScriptUndo
{
    /// <summary>No había transacción abierta: no quedaba nada pendiente.</summary>
    Nothing,

    /// <summary>Volvió al savepoint del comienzo: lo que estaba pendiente antes del script sigue en la transacción.</summary>
    ToScriptStart,

    /// <summary>Hizo rollback de la transacción, que el script abrió (al empezar o después de su último COMMIT).</summary>
    Transaction,
}
