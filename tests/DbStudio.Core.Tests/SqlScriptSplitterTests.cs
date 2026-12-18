using DbStudio.Core.Sql;

namespace DbStudio.Core.Tests;

public class SqlScriptSplitterTests
{
    [Fact]
    public void Parte_por_punto_y_coma_ignorando_strings_y_comentarios()
    {
        var parts = SqlScriptSplitter.Split(Neutral, "SELECT ';' FROM A; -- ; comentario\nSELECT 2 FROM B /* ; */ ;\n\nSELECT 3 FROM C");
        Assert.Equal(["SELECT ';' FROM A", "-- ; comentario\nSELECT 2 FROM B /* ; */", "SELECT 3 FROM C"], parts.Select(p => p.Text));
    }

    [Fact]
    public void Sin_punto_y_coma_es_una_sola_sentencia() =>
        Assert.Single(SqlScriptSplitter.Split(Neutral, "SELECT *\nFROM T\nWHERE A = 1"));

    [Fact]
    public void Ignora_sentencias_vacias() =>
        Assert.Equal(2, SqlScriptSplitter.Split(Neutral, ";;SELECT 1 FROM X;;  ;SELECT 2 FROM Y;").Count);

    [Theory]
    [InlineData(3, "SELECT 1 FROM A")]   // dentro de la primera
    [InlineData(16, "SELECT 1 FROM A")]  // justo después del ';' de la primera
    [InlineData(17, "SELECT 2 FROM B")]  // al inicio de la segunda línea
    [InlineData(22, "SELECT 2 FROM B")]  // dentro de la segunda
    public void Encuentra_la_sentencia_bajo_el_cursor(int caret, string expected) =>
        Assert.Equal(expected, SqlScriptSplitter.AtCaret(Neutral, "SELECT 1 FROM A;\nSELECT 2 FROM B;", caret)?.Text);
}
