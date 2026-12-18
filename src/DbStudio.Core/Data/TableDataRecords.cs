using DbStudio.Core.Results;

namespace DbStudio.Core.Data;

/// <summary>Una página de la pestaña «Datos»; <paramref name="HasMore"/>: hay más filas después.</summary>
public sealed record TablePage(ColumnInfo[] Columns, IReadOnlyList<object[]> Rows, bool HasMore);

/// <summary>Resultado de «Aplicar»: o se guardó todo, o no se guardó nada (y por qué).</summary>
/// <param name="Failed">La sentencia que falló (no encontró la fila, o el servidor dio error).</param>
/// <param name="RowsAffected">Filas que tocó la que falló: 0 = la fila cambió o ya no está; más de 1 = la clave no es única.</param>
public sealed record ApplyResult(bool Ok, int Applied, ChangeStatement? Failed = null, int RowsAffected = 1, string? Error = null)
{
    /// <summary>Lo que devolvió cada INSERT (por la clave interna de la fila nueva): la fila como quedó en la base.</summary>
    public IReadOnlyDictionary<string, object[]> Inserted { get; init; } = new Dictionary<string, object[]>();
}

/// <summary>Las filas leídas para comparar los datos de una tabla; <paramref name="TooMany"/>: había más que el tope.</summary>
public sealed record TableRows(IReadOnlyList<ColumnInfo> Columns, IReadOnlyList<object?[]> Rows, bool TooMany);
