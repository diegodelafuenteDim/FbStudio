using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace DbStudio.Core.Tests;

/// <summary>
/// La base común (Core, Workspace y Ui) no depende de un motor: no referencia los módulos Firebird ni PostgreSQL, ni
/// FirebirdClient ni Npgsql, y
/// no nombra tablas del sistema de Firebird (RDB$, MON$, SEC$) fuera de la lista de excepciones. Las excepciones son
/// modelos y textos que se generalizan en la etapa 2. Si una excepción desaparece o cambia de cantidad, la prueba
/// también falla: así la lista queda al día.
/// </summary>
public partial class EngineBoundaryTests
{
    private static readonly string[] CommonProjects = ["DbStudio.Core", "DbStudio.Workspace", "DbStudio.Ui"];

    /// <summary>Archivo (desde src) y cuántas líneas con RDB$, MON$, SEC$ o FirebirdSql tiene hoy.</summary>
    private static readonly Dictionary<string, int> Exceptions = new()
    {
        // Modelos que todavía tienen campos o comentarios de Firebird (etapa 2).
        ["DbStudio.Core/Metadata/DatabaseSchema.cs"] = 4,
        ["DbStudio.Core/Metadata/DdlModel.cs"] = 5,
        ["DbStudio.Core/Metadata/NBackupStatus.cs"] = 2,
        ["DbStudio.Core/Metadata/SchemaAreas.cs"] = 1,
        ["DbStudio.Core/Metadata/ServerInfo.cs"] = 2,
        ["DbStudio.Core/Metadata/ServerMode.cs"] = 4,
        ["DbStudio.Core/Results/QueryOutcome.cs"] = 1,
        ["DbStudio.Core/Security/SecurityModel.cs"] = 3,
        ["DbStudio.Core/Sql/SqlShape.cs"] = 1,
        ["DbStudio.Workspace/MonitorQueryStore.cs"] = 1,
        // Textos y comentarios de la interfaz común que nombran tablas de Firebird.
        ["DbStudio.Core/Resources/CoreStrings.resx"] = 2,
        ["DbStudio.Core/Resources/CoreStrings.en.resx"] = 2,
        ["DbStudio.Ui/Resources/Strings.resx"] = 4,
        ["DbStudio.Ui/Resources/Strings.en.resx"] = 4,
        ["DbStudio.Ui/ViewModels/EditorTabViewModel.cs"] = 2,
    };

    private static string Src([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", "..", "src"));

    [Fact]
    public void La_base_comun_no_referencia_un_motor()
    {
        string[] engines = ["Firebird", "Postgres", "Npgsql"];
        var found = CommonProjects
            .SelectMany(p => File.ReadLines(Path.Combine(Src(), p, p + ".csproj"))
                .Where(l => (l.Contains("ProjectReference") || l.Contains("PackageReference")) && engines.Any(l.Contains))
                .Select(l => $"{p}: {l.Trim()}"))
            .ToList();
        Assert.True(found.Count == 0, "La base común referencia un motor:\n" + string.Join("\n", found));
    }

    [Fact]
    public void La_base_comun_nombra_tablas_de_Firebird_solo_en_las_excepciones()
    {
        var src = Src();
        var counts = CommonProjects
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(src, p), "*", SearchOption.AllDirectories))
            .Where(f => Path.GetExtension(f) is ".cs" or ".axaml" or ".resx")
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Select(f => (File: Path.GetRelativePath(src, f).Replace(Path.DirectorySeparatorChar, '/'),
                          Lines: File.ReadLines(f).Count(l => FirebirdNames().IsMatch(l))))
            .Where(x => x.Lines > 0)
            .ToDictionary(x => x.File, x => x.Lines);

        var problems = counts.Where(c => !Exceptions.TryGetValue(c.Key, out var allowed) || allowed != c.Value)
            .Select(c => $"{c.Key}: {c.Value} líneas (la lista dice {(Exceptions.TryGetValue(c.Key, out var a) ? a : 0)})")
            .Concat(Exceptions.Where(e => !counts.ContainsKey(e.Key)).Select(e => $"{e.Key}: ya no tiene; sacalo de la lista"))
            .ToList();
        Assert.True(problems.Count == 0, "Nombres de Firebird en la base común fuera de la lista:\n" + string.Join("\n", problems));
    }

    [GeneratedRegex(@"RDB\$|MON\$|SEC\$|FirebirdSql")]
    private static partial Regex FirebirdNames();
}
