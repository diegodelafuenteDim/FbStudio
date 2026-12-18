using DbStudio.Core.Sql;

namespace DbStudio.Core.Tests;

public class StatementClassifierTests
{
    [Theory]
    [InlineData("SELECT * FROM T", StatementKind.Select, "SELECT")]
    [InlineData("  -- comentario\n select 1 from una_fila", StatementKind.Select, "SELECT")]
    [InlineData("/* bloque */ WITH x AS (SELECT 1 FROM UNA_FILA) SELECT * FROM x", StatementKind.Select, "WITH")]
    [InlineData("INSERT INTO T (A) VALUES (1)", StatementKind.Dml, "INSERT")]
    [InlineData("MERGE INTO T USING S ON T.ID = S.ID WHEN MATCHED THEN UPDATE SET A = S.A", StatementKind.Dml, "MERGE")]
    [InlineData("CREATE TABLE T (A INTEGER)", StatementKind.Ddl, "CREATE")]
    [InlineData("GRANT SELECT ON T TO ROLE READER", StatementKind.Ddl, "GRANT")]
    [InlineData("COMMIT", StatementKind.Transaction, "COMMIT")]
    [InlineData("ROLLBACK", StatementKind.Transaction, "ROLLBACK")]
    [InlineData("   ", StatementKind.Empty, "")]
    [InlineData("-- solo un comentario", StatementKind.Empty, "")]
    public void Clasifica_por_la_primera_palabra_clave(string sql, StatementKind kind, string keyword)
    {
        var info = StatementClassifier.Classify(Neutral, sql);
        Assert.Equal(kind, info.Kind);
        Assert.Equal(keyword, info.Keyword);
    }

    [Theory]
    [InlineData("DELETE FROM T", true)]
    [InlineData("UPDATE T SET A = 1", true)]
    [InlineData("DELETE FROM T WHERE ID = 1", false)]
    [InlineData("UPDATE T SET A = (SELECT MAX(B) FROM S WHERE S.ID = 1)", true)] // el WHERE está en la subconsulta
    [InlineData("UPDATE T SET A = 'WHERE'", true)]                               // WHERE dentro de un string
    [InlineData("update t set a = 1 -- where id = 1", true)]                       // WHERE comentado
    [InlineData("UPDATE T SET A = 1\nWHERE ID IN (SELECT ID FROM S)", false)]
    public void Detecta_UPDATE_DELETE_sin_WHERE(string sql, bool affectsAll) =>
        Assert.Equal(affectsAll, StatementClassifier.Classify(Neutral, sql).AffectsAllRows);

    [Theory]
    [InlineData("MERGE INTO T USING S ON 1 = 1 WHEN MATCHED THEN DELETE", true)]
    [InlineData("MERGE INTO T USING S ON T.ID = S.ID WHEN MATCHED AND S.BAJA = 1 THEN DELETE", false)]
    [InlineData("MERGE INTO T USING S ON T.ID = S.ID WHEN MATCHED THEN UPDATE SET A = S.A", false)]
    public void Detecta_MERGE_y_EXECUTE_BLOCK_que_tocan_todas_las_filas(string sql, bool affectsAll) =>
        Assert.Equal(affectsAll, StatementClassifier.Classify(Neutral, sql).AffectsAllRows);

    [Theory]
    [InlineData("SELECT NEXT VALUE FOR G FROM UNA_FILA", true)]
    [InlineData("SELECT * FROM T -- NEXT VALUE FOR G", false)]                  // comentado
    public void Detecta_lo_que_mueve_un_generador(string sql, bool changes) =>
        Assert.Equal(changes, StatementClassifier.Classify(Neutral, sql).ChangesSequences);
}
