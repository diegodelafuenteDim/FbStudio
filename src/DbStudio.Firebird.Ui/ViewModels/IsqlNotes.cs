using DbStudio.Core.Profiles;
using DbStudio.Core.Sql;
using DbStudio.Firebird.Ui.Resources;

namespace DbStudio.Firebird.Ui.ViewModels;

/// <summary>Qué dice FbStudio de una orden de isql en un script o sola (D-120).</summary>
internal static class IsqlNotes
{
    /// <summary>El renglón del registro: qué hace FbStudio con la orden.</summary>
    /// <param name="bail">Para SET BAIL: si desde ahí el script se detiene ante un error.</param>
    public static string Note(IsqlCommand c, ConnectionProfile profile, bool bail) => c.Kind switch
    {
        IsqlKind.Bail => string.Format(bail ? FirebirdStrings.IsqlBailOn : FirebirdStrings.IsqlBailOff, c.Text),
        IsqlKind.End => string.Format(FirebirdStrings.IsqlEnd, c.Text),
        IsqlKind.Names when SameCharset(c.Argument, profile.Charset) => string.Format(FirebirdStrings.IsqlNames, c.Text, profile.Charset),
        IsqlKind.Names => string.Format(FirebirdStrings.IsqlNamesDiffers, c.Text, profile.Charset),
        IsqlKind.Dialect => string.Format(FirebirdStrings.IsqlDialect, c.Text),
        IsqlKind.AutoDdl => string.Format(FirebirdStrings.IsqlAutoDdl, c.Text),
        // Sin lo que sigue: la ruta de una DLL no dice nada.
        IsqlKind.ClientLib => string.Format(FirebirdStrings.IsqlClientLib, c.Name),
        IsqlKind.Show => string.Format(FirebirdStrings.IsqlShow, c.Text),
        IsqlKind.OutputOff => string.Format(FirebirdStrings.IsqlOutputOff, c.Text),
        IsqlKind.Shell => string.Format(FirebirdStrings.IsqlShell, c.Name),
        IsqlKind.Input => string.Format(FirebirdStrings.IsqlInput, c.Text),
        IsqlKind.Output => string.Format(FirebirdStrings.IsqlOutput, c.Text),
        // Sin lo que sigue: CONNECT y CREATE DATABASE suelen llevar usuario y contraseña.
        IsqlKind.OtherDatabase => string.Format(FirebirdStrings.IsqlOtherDatabase, c.Name),
        IsqlKind.OtherDialect => string.Format(FirebirdStrings.IsqlOtherDialect, c.Text),
        IsqlKind.PlanOnly => string.Format(FirebirdStrings.IsqlPlanOnly, c.Text),
        IsqlKind.Interactive => string.Format(FirebirdStrings.IsqlInteractive, c.Name),
        _ => string.Format(FirebirdStrings.IsqlDisplay, c.Text),
    };

    /// <summary>La orden sola (F9 con una sentencia, Ctrl+Enter): no va al servidor.</summary>
    public static string Alone(IsqlCommand c, ConnectionProfile profile) => c.Kind switch
    {
        IsqlKind.Bail or IsqlKind.End => string.Format(FirebirdStrings.IsqlOnlyInScript, c.Text),
        _ => Note(c, profile, bail: false),
    };

    /// <summary>UTF8 y UTF-8, ISO8859_1 e iso8859_1: lo mismo. Sin argumento no se compara.</summary>
    private static bool SameCharset(string requested, string connection) =>
        requested.Length == 0
        || string.Equals(Normalize(requested), Normalize(connection), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string charset) => charset.Trim().Trim('\'', '"').Replace("-", "");
}
