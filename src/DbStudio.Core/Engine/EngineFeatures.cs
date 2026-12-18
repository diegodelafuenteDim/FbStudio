namespace DbStudio.Core.Engine;

/// <summary>
/// Lo que tiene un motor además de lo de todos (consultas, scripts, plan, estructura, DDL y la pestaña Datos). La
/// interfaz muestra solo lo que tiene el motor: un menú o una opción de algo que el motor no hace no aparece.
/// </summary>
[Flags]
public enum EngineFeatures
{
    None = 0,

    /// <summary>El script de la base y su documentación (<see cref="IDatabaseEngine.Scripts"/>).</summary>
    SchemaScript = 1 << 0,

    /// <summary>Comparar la estructura de dos bases y armar el script que las iguala.</summary>
    CompareSchemas = 1 << 1,

    /// <summary>Comparar los datos de una tabla entre dos bases (<see cref="IDatabaseEngine.ReadTableAsync"/>).</summary>
    CompareData = 1 << 2,

    /// <summary>Importar filas de un archivo a una tabla (<see cref="IDatabaseEngine.ImportAsync"/>).</summary>
    Import = 1 << 3,

    /// <summary>Generar datos de prueba para una tabla.</summary>
    TestData = 1 << 4,

    /// <summary>El conector MCP para asistentes de IA: el modo «mcp» del ejecutable, su pestaña en Opciones y el permiso de cada registro.</summary>
    Assistants = 1 << 5,

    /// <summary>El monitoreo del servidor y sus opciones (la transacción más vieja).</summary>
    Monitoring = 1 << 6,

    All = SchemaScript | CompareSchemas | CompareData | Import | TestData | Assistants | Monitoring,
}
