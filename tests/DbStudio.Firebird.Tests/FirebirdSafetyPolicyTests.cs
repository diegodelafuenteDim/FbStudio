using DbStudio.Core.Profiles;
using DbStudio.Core.Sql;

namespace DbStudio.Firebird.Tests;

/// <summary>La política de seguridad con sentencias de Firebird: EXECUTE PROCEDURE, EXECUTE BLOCK y GEN_ID.</summary>
[Trait("Category", "NoDatabase")]
public class FirebirdSafetyPolicyTests
{
    private static ConnectionProfile Profile(ProfileEnvironment env = ProfileEnvironment.Desarrollo, bool readOnly = false) =>
        new() { Name = "sucursal", Host = "srv", Database = "sucursal", User = "U", Environment = env, ReadOnly = readOnly };

    private static SafetyVerdict Verdict(ConnectionProfile p, string sql) =>
        SafetyPolicy.Evaluate(p, StatementClassifier.Classify(Fb, sql)).Verdict;

    [Theory]
    [InlineData("EXECUTE PROCEDURE P")]
    [InlineData("EXECUTE BLOCK AS BEGIN END")]
    public void Perfil_de_solo_lectura_bloquea_lo_que_modifica(string sql) =>
        Assert.Equal(SafetyVerdict.Block, Verdict(Profile(readOnly: true), sql));

    [Theory]
    [InlineData("SELECT GEN_ID(G, 1) FROM RDB$DATABASE", SafetyVerdict.Block)]
    [InlineData("SELECT GEN_ID(G, 0) FROM RDB$DATABASE", SafetyVerdict.Allow)]
    public void Solo_lectura_no_deja_mover_un_generador(string sql, SafetyVerdict verdict) =>
        Assert.Equal(verdict, Verdict(Profile(readOnly: true), sql));

    [Theory]
    [InlineData("EXECUTE BLOCK AS BEGIN DELETE FROM T; END")]
    public void MERGE_y_EXECUTE_BLOCK_que_borran_todo_piden_confirmacion(string sql) =>
        Assert.Equal(SafetyVerdict.Confirm, Verdict(Profile(), sql));
}
