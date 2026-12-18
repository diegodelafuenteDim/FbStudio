using DbStudio.Core.Sql;
using DbStudio.Core.Tests;

namespace DbStudio.Workspace.Tests;

/// <summary>
/// El dialecto neutro de las pruebas de la base (<see cref="NeutralDialect"/>, el mismo archivo que DbStudio.Core.Tests),
/// para lo que recibe uno: las consultas propias del monitoreo. Lo de Firebird se prueba en DbStudio.Firebird.Tests.
/// </summary>
internal static class TestDialect
{
    public static ISqlDialect Neutral { get; } = NeutralDialect.Instance;
}
