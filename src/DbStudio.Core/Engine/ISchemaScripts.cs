using DbStudio.Core.Metadata;

namespace DbStudio.Core.Engine;

/// <summary>
/// Los scripts que arma el motor con la estructura leída (<see cref="IMetadataSource.ReadSchemaAsync"/>): el de la base
/// entera (Herramientas › Script de la base), su documentación en HTML y el que iguala una base a otra (Comparar
/// bases). Cada motor escribe su DDL.
/// </summary>
public interface ISchemaScripts
{
    /// <summary>El encabezado del script de la base: cuál, dónde está, cuándo y con qué juego de caracteres.</summary>
    string ScriptHeader(string database, string location, DateTime when, string? charset);

    /// <summary>El script de la base con lo elegido en <paramref name="options"/>.</summary>
    string Script(DatabaseSchema schema, SchemaScriptOptions options, string? header = null);

    /// <summary>La documentación de la base en HTML.</summary>
    string Documentation(DatabaseSchema schema, string database, DateTime when, bool includeSources);

    /// <summary>Las diferencias entre dos bases, cada una con lo que hay que ejecutar en el destino para igualarla.</summary>
    IReadOnlyList<SchemaDifference> Compare(DatabaseSchema source, DatabaseSchema target, SchemaCompareOptions options);

    /// <summary>El encabezado del script para igualar: de qué base a cuál y cuándo.</summary>
    string CompareHeader(string source, string target, DateTime when);

    /// <summary>El script que iguala el destino al origen con las diferencias elegidas, en el orden de sus etapas.</summary>
    string CompareScript(IEnumerable<SchemaDifference> differences, string? header = null);
}
