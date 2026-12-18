using DbStudio.Core.Sql;

namespace DbStudio.Firebird.Tests;

/// <summary>El separador de scripts de Firebird: SET TERM, procedimientos, triggers y paquetes con PSQL.</summary>
[Trait("Category", "NoDatabase")]
public class FirebirdScriptSplitterTests
{
    [Fact]
    public void Un_procedimiento_sin_SET_TERM_es_una_sola_sentencia()
    {
        const string proc = """
            CREATE OR ALTER PROCEDURE P (A INTEGER = CAST(1 AS INTEGER))
            RETURNS (N INTEGER)
            AS
            DECLARE VARIABLE X INTEGER;
            DECLARE VARIABLE Y INTEGER = 2;
            BEGIN
              X = CASE WHEN A > 0 THEN 1 ELSE 0 END;
              IF (X = 1) THEN
              BEGIN
                N = 1;
                SUSPEND;
              END
            END
            """;
        var parts = SqlScriptSplitter.Split(Fb, "SELECT 1 FROM A;\n" + proc + ";\nSELECT 2 FROM B;");
        Assert.Equal(3, parts.Count);
        Assert.Equal(proc, parts[1].Text);
        Assert.Equal("SELECT 2 FROM B", parts[2].Text);
    }

    [Fact]
    public void Entiende_SET_TERM_de_los_scripts_de_isql()
    {
        const string script = """
            SET TERM ^ ;
            CREATE TRIGGER T FOR X ACTIVE BEFORE INSERT POSITION 0 AS
            BEGIN
              NEW.ID = 1;
            END^
            EXECUTE BLOCK AS BEGIN END^
            SET TERM ; ^
            COMMIT;
            """;
        var parts = SqlScriptSplitter.Split(Fb, script);
        Assert.Equal(3, parts.Count);
        Assert.StartsWith("CREATE TRIGGER T", parts[0].Text);
        Assert.EndsWith("END", parts[0].Text);
        Assert.Equal("EXECUTE BLOCK AS BEGIN END", parts[1].Text);
        Assert.Equal("COMMIT", parts[2].Text);
    }

    [Fact]
    public void ALTER_TRIGGER_sin_cuerpo_termina_en_el_punto_y_coma() =>
        Assert.Equal(["ALTER TRIGGER T INACTIVE", "SELECT 1 FROM X"],
            SqlScriptSplitter.Split(Fb, "ALTER TRIGGER T INACTIVE;SELECT 1 FROM X").Select(p => p.Text));

    [Fact]
    public void Un_paquete_con_declaraciones_adentro_es_una_sola_sentencia()
    {
        const string pkg = "CREATE PACKAGE PKG AS BEGIN PROCEDURE P1 (A INTEGER); FUNCTION F1 RETURNS INTEGER; END";
        Assert.Equal([pkg, "SELECT 1 FROM X"], SqlScriptSplitter.Split(Fb, pkg + ";\nSELECT 1 FROM X;").Select(p => p.Text));
    }

    [Fact]
    public void El_cursor_dentro_de_un_procedimiento_toma_el_procedimiento_entero()
    {
        var text = "SELECT 1 FROM A;\nCREATE PROCEDURE P AS DECLARE X INTEGER; BEGIN X = 1; END;\nSELECT 2 FROM B;";
        var caret = text.IndexOf("X = 1", StringComparison.Ordinal);
        Assert.Equal("CREATE PROCEDURE P AS DECLARE X INTEGER; BEGIN X = 1; END", SqlScriptSplitter.AtCaret(Fb, text, caret)?.Text);
    }
}
