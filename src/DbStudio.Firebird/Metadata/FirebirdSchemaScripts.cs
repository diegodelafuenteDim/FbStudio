using DbStudio.Core.Engine;
using DbStudio.Core.Metadata;

namespace DbStudio.Firebird.Metadata;

/// <summary>
/// Los scripts de Firebird para las pantallas comunes: el de la base (<see cref="SchemaScriptWriter"/>), su documentación
/// (<see cref="SchemaDocumentation"/>) y el de igualar dos bases (<see cref="SchemaComparer"/>).
/// </summary>
public sealed class FirebirdSchemaScripts : ISchemaScripts
{
    public static FirebirdSchemaScripts Instance { get; } = new();

    public string ScriptHeader(string database, string location, DateTime when, string? charset) =>
        SchemaScriptWriter.Header(database, location, when, charset);

    public string Script(DatabaseSchema schema, SchemaScriptOptions options, string? header = null) =>
        SchemaScriptWriter.Write(schema, options, header);

    public string Documentation(DatabaseSchema schema, string database, DateTime when, bool includeSources) =>
        SchemaDocumentation.Html(schema, database, when, includeSources);

    public IReadOnlyList<SchemaDifference> Compare(DatabaseSchema source, DatabaseSchema target, SchemaCompareOptions options) =>
        SchemaComparer.Compare(source, target, options);

    public string CompareHeader(string source, string target, DateTime when) => SchemaComparer.Header(source, target, when);

    public string CompareScript(IEnumerable<SchemaDifference> differences, string? header = null) => SchemaComparer.Script(differences, header);
}
