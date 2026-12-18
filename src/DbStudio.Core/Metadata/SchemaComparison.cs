namespace DbStudio.Core.Metadata;

/// <summary>Qué se compara: los objetos de la base y, aparte, los permisos.</summary>
public enum SchemaItemKind
{
    Role,
    Domain,
    Generator,
    Exception,
    Table,
    Index,
    View,
    Procedure,
    Function,
    Package,
    Trigger,
    Privilege,
}

public enum SchemaChange
{
    /// <summary>Está en el origen y no en el destino: se crea.</summary>
    Added,

    /// <summary>Está en los dos con distinta definición: se modifica.</summary>
    Changed,

    /// <summary>Está solo en el destino: se borra solo si se pide.</summary>
    Removed,
}

/// <summary>Una sentencia del script para igualar, con la etapa en la que va (las etapas las pone el motor).</summary>
public sealed record SyncStatement(int Phase, string Sql, bool IsPsql = false, int Order = 0);

/// <summary>Una diferencia entre las dos bases, con lo que hay que ejecutar en el destino para igualarla.</summary>
/// <param name="Details">Qué cambió, en castellano («columna OBS: VARCHAR(100) → VARCHAR(200)»).</param>
/// <param name="SourceDdl">DDL en el origen (null si no está).</param>
/// <param name="TargetDdl">DDL en el destino (null si no está).</param>
public sealed record SchemaDifference(
    SchemaItemKind Kind, string Name, SchemaChange Change, IReadOnlyList<string> Details,
    string? SourceDdl, string? TargetDdl, IReadOnlyList<SyncStatement> Statements);

public sealed record SchemaCompareOptions
{
    /// <summary>Borrar en el destino lo que no está en el origen (objetos, columnas, índices, permisos). Por defecto, no.</summary>
    public bool DropExtra { get; init; }

    public bool Privileges { get; init; } = true;

    /// <summary>Dejar las columnas en el mismo orden que en el origen (ALTER … POSITION).</summary>
    public bool ColumnPositions { get; init; } = true;

    /// <summary>Comparar solo un área del origen (F-9), con sus reglas aplicadas a las dos bases; null, todo.</summary>
    public string? Area { get; init; }
}
