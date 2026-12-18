using DbStudio.Core.Sql;
using DbStudio.Firebird.Sql;

namespace DbStudio.Firebird.Tests;

/// <summary>El dialecto de Firebird, para las piezas comunes que lo reciben.</summary>
internal static class TestDialect
{
    public static ISqlDialect Fb { get; } = FirebirdDialect.Instance;
}
