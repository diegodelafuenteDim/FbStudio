using DbStudio.Core.Sql;

namespace DbStudio.Core.Tests;

/// <summary>
/// El dialecto con el que se prueban las piezas comunes: uno neutro, que no es de ningún motor (<see cref="NeutralDialect"/>).
/// Lo que depende de la sintaxis de Firebird se prueba en DbStudio.Firebird.Tests; lo de PostgreSQL, en DbStudio.Postgres.Tests.
/// </summary>
internal static class TestDialect
{
    public static ISqlDialect Neutral { get; } = NeutralDialect.Instance;
}
