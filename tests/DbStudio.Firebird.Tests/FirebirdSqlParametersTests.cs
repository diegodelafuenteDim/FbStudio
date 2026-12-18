using System.Globalization;
using DbStudio.Core.Sql;

namespace DbStudio.Firebird.Tests;

/// <summary>Los parámetros con lo propio de Firebird: los textos q'…', EXECUTE PROCEDURE y EXECUTE BLOCK.</summary>
[Trait("Category", "NoDatabase")]
public class FirebirdSqlParametersTests
{
    [Theory]
    [InlineData("SELECT q'{it's :x?}' FROM T")]                               // texto q'…'
    public void No_busca_dentro_de_textos_comentarios_ni_comillas(string sql)
    {
        var p = SqlParameters.Find(Fb, sql);
        Assert.True(p.IsEmpty);
        Assert.Equal(sql, p.Sql);
    }

    [Theory]
    [InlineData("EXECUTE PROCEDURE P_TURNOS(?)", true)]
    [InlineData("EXECUTE BLOCK AS DECLARE X INT; BEGIN SELECT 1 FROM RDB$DATABASE INTO :X; END", false)]
    public void Solo_en_consultas_y_DML_no_en_PSQL(string sql, bool applies) =>
        Assert.Equal(applies, SqlParameters.Applies(Fb, StatementClassifier.Classify(Fb, sql)));
}
