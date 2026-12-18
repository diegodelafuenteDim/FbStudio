using DbStudio.Core.Sql;

namespace DbStudio.Firebird.Tests;

/// <summary>El autocompletado con las palabras de Firebird: generadores, excepciones, paquetes y GEN_ID.</summary>
[Trait("Category", "NoDatabase")]
public class FirebirdSqlCompletionTests
{
    private static readonly MetadataCatalog Catalog = new(
        [("TURNOS", "CODIGO"), ("TURNOS", "FECHA"), ("TURNOS", "MEDICO"), ("PACIENTES", "CODIGO"), ("PACIENTES", "EMAIL")],
        [("TURNOS_LIBRES", "FECHA"), ("TURNOS_LIBRES", "HORA"), ("ACTUALIZAR", null)],
        [("PKG_TURNOS.DESDE", "FECHA"), ("PKG_TURNOS.DESDE", "MEDICO")])
    {
        Functions = ["F_DOBLE", "F_EDAD"],
        Packages = ["PKG_TURNOS"],
        PackageMembers = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase) { ["PKG_TURNOS"] = ["CANTIDAD", "RECALCULAR"] },
        Generators = ["G_TURNOS", "G_PACIENTES"],
        Exceptions = ["E_TURNO"],
        Signatures = new Dictionary<string, RoutineSignature>(StringComparer.OrdinalIgnoreCase)
        {
            ["TURNOS_LIBRES"] = new("TURNOS_LIBRES", [new("DESDE", "DATE"), new("HASTA", "DATE", HasDefault: true)]),
            ["F_DOBLE"] = new("F_DOBLE", [new("X", "INTEGER")], "INTEGER"),
            ["PKG_TURNOS.CANTIDAD"] = new("PKG_TURNOS.CANTIDAD", [new("MEDICO", "INTEGER")], "INTEGER"),
            ["PKG_TURNOS.RECALCULAR"] = new("PKG_TURNOS.RECALCULAR", []),
        },
    };

    private static string[] Texts(string sqlWithCaret)
    {
        var caret = sqlWithCaret.IndexOf('|');
        return SqlCompletion.Suggest(Fb, sqlWithCaret.Remove(caret, 1), caret, Catalog).Items.Select(i => i.Text).ToArray();
    }

    [Fact]
    public void Generadores_excepciones_funciones_y_paquetes()
    {
        Assert.Equal(["G_TURNOS"], Texts("SELECT GEN_ID(G_T|, 1) FROM RDB$DATABASE"));
        Assert.Equal(["G_TURNOS", "G_PACIENTES"], Texts("SELECT NEXT VALUE FOR | FROM RDB$DATABASE"));
        Assert.Equal(["E_TURNO"], Texts("EXECUTE BLOCK AS BEGIN EXCEPTION |"));
        Assert.Equal(["F_DOBLE"], Texts("SELECT F_D| FROM TURNOS"));
        Assert.Equal(["PKG_TURNOS"], Texts("SELECT PKG| FROM TURNOS"));
        Assert.Equal(["CANTIDAD", "RECALCULAR"], Texts("SELECT PKG_TURNOS.| FROM RDB$DATABASE"));
        // EXECUTE PROCEDURE: procedimientos y paquetes, no tablas.
        Assert.Equal(["ACTUALIZAR", "TURNOS_LIBRES", "PKG_TURNOS"], Texts("EXECUTE PROCEDURE |"));
    }

    [Fact]
    public void Kinds_de_lo_que_se_ofrece()
    {
        var items = SqlCompletion.Suggest(Fb, "SELECT PKG_TURNOS.", 18, Catalog).Items;
        Assert.Equal([CompletionKind.Function, CompletionKind.Procedure], items.Select(i => i.Kind));
        Assert.Equal(CompletionKind.Generator, SqlCompletion.Suggest(Fb, "SELECT GEN_ID(", 14, Catalog).Items[0].Kind);
    }
}
