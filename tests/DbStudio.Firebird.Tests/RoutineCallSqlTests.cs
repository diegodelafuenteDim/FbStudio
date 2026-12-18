using DbStudio.Core.Sql;

namespace DbStudio.Firebird.Tests;

/// <summary>«Generar SQL» de procedimientos y funciones.</summary>
[Trait("Category", "NoDatabase")]
public class RoutineCallSqlTests
{
    [Fact]
    public void Llamadas_con_un_parametro_por_entrada()
    {
        var desde = new RoutineSignature("P_TURNOS_DESDE", [new("DESDE", "DATE"), new("HASTA", "DATE", HasDefault: true)]);
        Assert.Equal("SELECT *\nFROM P_TURNOS_DESDE(:DESDE, :HASTA)", RoutineCallSql.Procedure(Fb, desde, selectable: true));
        Assert.Equal("EXECUTE PROCEDURE P_TURNOS_DESDE(:DESDE, :HASTA)", RoutineCallSql.Procedure(Fb, desde, selectable: false));
        Assert.Equal("EXECUTE PROCEDURE P_CONTAR", RoutineCallSql.Procedure(Fb, new RoutineSignature("P_CONTAR", []), selectable: false));
        Assert.Equal("EXECUTE PROCEDURE PKG_TURNOS.\"Recalcular\"(:Desde_1)",
            RoutineCallSql.Procedure(Fb, new RoutineSignature("PKG_TURNOS.Recalcular", [new("Desde 1", "INTEGER")]), selectable: false));

        Assert.Equal("SELECT F_DOBLE(:X)\nFROM RDB$DATABASE", RoutineCallSql.Function(Fb, new RoutineSignature("F_DOBLE", [new("X", "INTEGER")], "INTEGER")));
        Assert.Equal("SELECT RTRIM(?)\nFROM RDB$DATABASE", RoutineCallSql.Function(Fb, new RoutineSignature("RTRIM", [new("", "CSTRING(255)")], "CSTRING(255)"))); // UDF
        Assert.Equal(["DESDE", "HASTA"], SqlParameters.Find(Fb, RoutineCallSql.Procedure(Fb, desde, selectable: false)).Names);
    }
}
