using System.Globalization;
using DbStudio.Core.Import;

namespace DbStudio.Firebird.Tests;

/// <summary>Los nombres de columna al importar, con el largo máximo de Firebird 3 (31 caracteres).</summary>
[Trait("Category", "NoDatabase")]
public class FirebirdImportSchemaTests
{
    [Theory]
    [InlineData("una columna con un nombre larguísimo de verdad", "UNA_COLUMNA_CON_UN_NOMBRE_LARGU")]
    public void Arma_nombres_sin_comillas(string text, string expected) => Assert.Equal(expected, ImportSchema.Identifier(Fb, text, "COLUMNA"));
}
