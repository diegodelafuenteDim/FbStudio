using DbStudio.Firebird;
using DbStudio.Firebird.Ui.Views;
using DbStudio.Ui;

namespace FbStudio.App;

/// <summary>
/// Raíz de composición de FbStudio: arma la interfaz común con el motor Firebird, sus pantallas propias (Monitoreo,
/// Trace, Estadísticas, Mantenimiento, Usuarios y permisos, Datos del servidor) y lo propio del producto (nombre,
/// enlaces, componentes de terceros, versión, manual, registro de cambios e íconos de este ejecutable). Program la
/// llama al arrancar y las pruebas al cargarse.
/// </summary>
internal static class Composition
{
    private static bool _registered;

    /// <summary>Una sola vez: Main y BuildAvaloniaApp la llaman los dos.</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        AppServices.Register(new FirebirdEngine(), new FirebirdScreens());
        AppInfo.Register(new ProductInfo(
            Name: "FbStudio",
            Author: "Diego de la Fuente",
            Year: "2026",
            RepositoryUrl: "https://github.com/diegodelafuenteDim/FbStudio",
            ThirdParty:
            [
                ("Avalonia", "MIT"),
                ("AvaloniaEdit + TextMate", "MIT"),
                ("Semi.Avalonia", "MIT"),
                ("Material.Icons.Avalonia", "MIT"),
                ("CommunityToolkit.Mvvm", "MIT"),
                ("Msagl (Microsoft Automatic Graph Layout)", "MIT"),
                ("FirebirdSql.Data.FirebirdClient", "IDPL 1.0"),
                ("Microsoft.Data.Sqlite / SQLitePCLRaw", "MIT / Apache-2.0"),
                ("SkiaSharp / HarfBuzzSharp", "MIT"),
                ("ANGLE", "BSD-3-Clause"),
            ],
            Assembly: typeof(Composition).Assembly,
            WindowIcon: new Uri("avares://FbStudio/Assets/fbstudio.ico"),
            Logo: new Uri("avares://FbStudio/Assets/fbstudio.png")));
    }
}
