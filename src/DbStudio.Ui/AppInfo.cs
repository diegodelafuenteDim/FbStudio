using System.Reflection;

namespace DbStudio.Ui;

/// <summary>
/// Datos del producto para «Acerca de» y los enlaces (repositorio, pedidos, licencia). Salen del producto que registró el
/// ejecutable al arrancar (<see cref="Register"/>).
/// </summary>
public static class AppInfo
{
    private static ProductInfo? _product;

    /// <summary>El producto que registró el ejecutable (FbStudio).</summary>
    public static ProductInfo Product =>
        _product ?? throw new InvalidOperationException("El ejecutable no registró el producto (AppInfo.Register).");

    /// <summary>Lo llama el ejecutable al arrancar, antes de abrir ventanas: también pone los textos del producto.</summary>
    public static void Register(ProductInfo product)
    {
        _product = product;
        _changeLog = null;
        ProductTexts.Apply(product);
    }

    public static string Name => Product.Name;
    public static string Author => Product.Author;
    public static string Year => Product.Year;

    /// <summary>El repositorio público y sus páginas; null si el producto todavía no tiene (no se muestran esos enlaces).</summary>
    public static string? RepositoryUrl => Product.RepositoryUrl;
    public static string? IssuesUrl => Repository("/issues/new/choose");
    public static string? BugReportUrl => Repository("/issues/new?template=bug_report.yml");
    public static string? FeatureRequestUrl => Repository("/issues/new?template=feature_request.yml");
    public static string? DiscussionsUrl => Repository("/discussions");
    public static string? LicenseUrl => Repository("/blob/main/LICENSE");
    public static string? ThirdPartyUrl => Repository("/blob/main/THIRD-PARTY-NOTICES.md");
    public static string? ChangeLogUrl => Repository("/blob/main/CHANGELOG.md");

    private static string? Repository(string page) => RepositoryUrl is { } url ? url + page : null;

    /// <summary>El ícono de todas las ventanas.</summary>
    public static Uri WindowIcon => Product.WindowIcon;

    /// <summary>La imagen de «Acerca de» y de las novedades.</summary>
    public static Uri Logo => Product.Logo;

    /// <summary>«0.1.0» y, si se compiló desde git, el commit («0.1.0 · 3d75868»): la del ejecutable.</summary>
    public static string Version
    {
        get
        {
            var assembly = Product.Assembly;
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (string.IsNullOrWhiteSpace(informational)) return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            var plus = informational.IndexOf('+');
            if (plus < 0) return informational;
            var commit = informational[(plus + 1)..];
            return $"{informational[..plus]} · {(commit.Length > 7 ? commit[..7] : commit)}";
        }
    }

    /// <summary>Versión y sistema, para pegar en un reporte: «FbStudio 0.2.0 · 3d75868 · Windows 11 … · X64».</summary>
    public static string ReportInfo =>
        $"{Name} {Version} · {System.Runtime.InteropServices.RuntimeInformation.OSDescription.Trim()} · {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}";

    /// <summary>Solo el número («0.1.0»), sin el commit: el de la sección del registro de cambios.</summary>
    public static string VersionNumber => Version.Split(' ')[0];

    private static IReadOnlyList<Core.ChangeLogVersion>? _changeLog;

    /// <summary>El registro de cambios que va adentro del ejecutable (CHANGELOG.md); vacío si no está.</summary>
    public static IReadOnlyList<Core.ChangeLogVersion> ChangeLog => _changeLog ??= LoadChangeLog();

    private static IReadOnlyList<Core.ChangeLogVersion> LoadChangeLog()
    {
        using var stream = Product.Assembly.GetManifestResourceStream($"{Name}.CHANGELOG.md");
        if (stream is null) return [];
        using var reader = new StreamReader(stream);
        return Core.ChangeLog.Parse(reader.ReadToEnd());
    }

    /// <summary>Componentes de terceros que van con la app (el detalle está en THIRD-PARTY-NOTICES.md).</summary>
    public static IReadOnlyList<(string Name, string License)> ThirdParty => Product.ThirdParty;
}
