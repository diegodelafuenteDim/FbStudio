using DbStudio.Core.Sql;

namespace DbStudio.Firebird.Tests;

/// <summary>El clasificador con las sentencias de Firebird: UPDATE OR INSERT, RECREATE, SET GENERATOR, EXECUTE PROCEDURE y BLOCK, GEN_ID y q'…'.</summary>
[Trait("Category", "NoDatabase")]
public class FirebirdStatementClassifierTests
{
    [Theory]
    [InlineData("UPDATE OR INSERT INTO T (A) VALUES (1) MATCHING (A)", StatementKind.Dml, "UPDATE OR INSERT")]
    [InlineData("recreate view V as select 1 from rdb$database", StatementKind.Ddl, "RECREATE")]
    [InlineData("SET GENERATOR G TO 10", StatementKind.Ddl, "SET GENERATOR")]
    [InlineData("EXECUTE PROCEDURE P(1)", StatementKind.Execute, "EXECUTE PROCEDURE")]
    [InlineData("execute block as begin end", StatementKind.Execute, "EXECUTE BLOCK")]
    public void Clasifica_por_la_primera_palabra_clave(string sql, StatementKind kind, string keyword)
    {
        var info = StatementClassifier.Classify(Fb, sql);
        Assert.Equal(kind, info.Kind);
        Assert.Equal(keyword, info.Keyword);
    }

    [Theory]
    [InlineData("EXECUTE BLOCK AS BEGIN DELETE FROM T; END", true)]
    [InlineData("EXECUTE BLOCK AS BEGIN UPDATE T SET A = 1 WHERE ID = 1; END", false)]
    [InlineData("EXECUTE BLOCK AS BEGIN IF (1 = 1) THEN UPDATE T SET A = 1; END", true)]
    [InlineData("EXECUTE BLOCK AS DECLARE X INTEGER; BEGIN SELECT COUNT(*) FROM T INTO :X; END", false)]
    [InlineData("EXECUTE BLOCK AS BEGIN UPDATE OR INSERT INTO T (ID) VALUES (1) MATCHING (ID); END", false)]
    [InlineData("EXECUTE PROCEDURE BORRAR_TODO", false)]
    public void Detecta_MERGE_y_EXECUTE_BLOCK_que_tocan_todas_las_filas(string sql, bool affectsAll) =>
        Assert.Equal(affectsAll, StatementClassifier.Classify(Fb, sql).AffectsAllRows);

    [Theory]
    [InlineData("SELECT GEN_ID(G, 1) FROM RDB$DATABASE", true)]
    [InlineData("select gen_id(g, -5) from rdb$database", true)]
    [InlineData("SELECT GEN_ID(G, :PASO) FROM RDB$DATABASE", true)]
    [InlineData("SELECT GEN_ID(G, 0) FROM RDB$DATABASE", false)]                // solo lee el valor
    [InlineData("SELECT 'GEN_ID(G, 1)' FROM RDB$DATABASE", false)]              // dentro de un string
    public void Detecta_lo_que_mueve_un_generador(string sql, bool changes) =>
        Assert.Equal(changes, StatementClassifier.Classify(Fb, sql).ChangesSequences);

    [Theory]
    [InlineData("UPDATE T SET A = q'{WHERE}'", true)]
    [InlineData("UPDATE T SET A = Q'!it's WHERE!'", true)]
    [InlineData("UPDATE T SET A = q'(x)' WHERE ID = 1", false)]
    public void Un_literal_q_es_un_string(string sql, bool affectsAll)
    {
        Assert.Equal(affectsAll, StatementClassifier.Classify(Fb, sql).AffectsAllRows);
        Assert.Single(SqlLexer.Tokenize(Fb, sql), t => t.Kind == SqlTokenKind.String);
    }
}
