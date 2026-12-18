namespace DbStudio.Core.Metadata;

/// <summary>
/// Cómo se edita una vista: su tabla (si sale de una sola), las columnas de la vista que forman la clave primaria de
/// esa tabla (vacío = no se puede editar) y las que son expresiones (no se escriben).
/// </summary>
public sealed record ViewEditInfo(string? BaseTable, IReadOnlySet<string> KeyColumns, IReadOnlySet<string> ExpressionColumns)
{
    public bool IsEditable => KeyColumns.Count > 0;
}

/// <summary>Cuántos objetos de un tipo hay (en un schema o en la base).</summary>
public sealed record KindCount(DbObjectKind Kind, int Count);

/// <summary>Un schema con la cantidad de objetos de cada tipo, en el orden en que los muestra el árbol.</summary>
public sealed record SchemaObjects(string Name, IReadOnlyList<KindCount> Kinds)
{
    public int Total => Kinds.Sum(k => k.Count);
}

/// <summary>
/// Cómo se reparten los objetos de una base con schemas: los tipos de cada schema y los que son de la base entera (las
/// extensiones). El árbol va base → schema → tipo → objeto, con los de la base al final.
/// </summary>
public sealed record SchemaLayout(IReadOnlyList<SchemaObjects> Schemas, IReadOnlyList<KindCount> Database);

/// <summary>El DDL de un objeto, armado por el motor.</summary>
/// <remarks>
/// <see cref="Object"/> es el objeto que se leyó: el que se pidió o, si se pidió por nombre (una dependencia, un
/// resultado de la búsqueda), el que se encontró, con su schema.
/// </remarks>
/// <param name="Description">Comentario del objeto (COMMENT ON), para mostrarlo aparte.</param>
public sealed record ObjectScript(DbObject Object, string Ddl, string? Description);

public enum DependencyDirection
{
    /// <summary>Objetos que el objeto usa (tablas que lee un procedimiento, tabla a la que apunta una FK…).</summary>
    Uses,

    /// <summary>Objetos que usan al objeto (lo que se rompe si se borra o se cambia).</summary>
    UsedBy,
}

/// <param name="Detail">Columnas usadas, FK, "columna calculada", etc.</param>
public sealed record DbDependency(DependencyDirection Direction, DbObjectKind Kind, string Name, string? Detail);

/// <summary>Quién tiene abierta una transacción (sin permisos de administrador, el servidor puede mostrar solo las conexiones propias).</summary>
public sealed record TransactionOwner(long AttachmentId, string? User, string? Address, string? Process, DateTime? Since);

/// <summary>Avance de la lectura de la base entera: cuántos objetos van, de cuántos, y cuál se está leyendo.</summary>
public sealed record SchemaProgress(int Done, int Total, string Current);

public enum SearchArea
{
    Name,
    Source,
    Column,
    Description,
}

/// <param name="Detail">Columna encontrada o dato extra.</param>
/// <param name="Line">Línea en el DDL que se ve al abrir el objeto (no en la fuente guardada); null si no es una coincidencia
/// en la fuente o no se puede calcular (paquetes).</param>
public sealed record MetadataSearchHit(DbObjectKind Kind, string Name, SearchArea Area, string? Detail, int? Line, string Snippet);

public sealed record MetadataSearchOptions(bool Sources = true, bool Names = true, bool Columns = true, bool Descriptions = true, int MaxLinesPerObject = 20);
