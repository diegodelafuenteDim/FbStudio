using System.Text.Json;
using System.Text.Json.Serialization;
using DbStudio.Core.Profiles;

namespace DbStudio.Workspace;

/// <summary>
/// Perfiles en profiles.json (sin contraseñas), en la carpeta del producto: %APPDATA%\FbStudio (Windows),
/// ~/.config/FbStudio (Linux y macOS), y lo mismo con el nombre de otro producto (PgWorks).
/// Las contraseñas van al <see cref="ISecretStore"/>: DPAPI, el llavero del escritorio o el Llavero de macOS.
/// </summary>
public sealed class ProfileStore(string folder, ISecretStore secrets)
{
    /// <summary>Si las contraseñas se recuerdan al volver a abrir FbStudio (sin llavero del sistema, no).</summary>
    public bool SavesPasswords => secrets.IsPersistent;

    /// <summary>
    /// La carpeta de los archivos del usuario de un producto (registros, llavero de Windows, historial, opciones):
    /// %APPDATA%\&lt;producto&gt; en Windows y ~/.config/&lt;producto&gt; en Linux y macOS.
    /// </summary>
    public static string FolderFor(string product) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), product);

    private string FilePath => Path.Combine(folder, "profiles.json");

    public IReadOnlyList<ConnectionProfile> Load()
    {
        if (!File.Exists(FilePath)) return [];
        return JsonSerializer.Deserialize(File.ReadAllText(FilePath), WorkspaceJsonContext.Default.ListConnectionProfile) ?? [];
    }

    public void Save(IEnumerable<ConnectionProfile> profiles)
    {
        PrivateFiles.EnsureFolder(folder);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(profiles.OrderBy(p => p.Name).ToList(), WorkspaceJsonContext.Default.ListConnectionProfile));
        PrivateFiles.Restrict(tmp);
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>Alta o modificación. Si <paramref name="password"/> es null se conserva la guardada.</summary>
    public void Upsert(ConnectionProfile profile, string? password)
    {
        var all = Load().Where(p => p.Id != profile.Id).Append(profile);
        Save(all);
        if (password is not null) secrets.Set(SecretKey(profile.Id), password);
    }

    public void Delete(Guid id)
    {
        Save(Load().Where(p => p.Id != id));
        secrets.Remove(SecretKey(id));
    }

    public string? GetPassword(Guid id) => secrets.Get(SecretKey(id));

    /// <summary>Se olvida la contraseña guardada (p. ej. el registro pasó a apuntar a otro servidor).</summary>
    public void ForgetPassword(Guid id) => secrets.Remove(SecretKey(id));

    private static string SecretKey(Guid id) => $"profile-{id:N}";
}

/// <summary>JSON generado en compilación (sin reflexión: compatible con trimming/AOT).</summary>
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<ConnectionProfile>))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(List<CustomMonitorQuery>))]
[JsonSerializable(typeof(Dictionary<string, GridLayoutEntry>))]
[JsonSerializable(typeof(ProfileBackupFile))]
[JsonSerializable(typeof(ProfileBackupContent))]
[JsonSerializable(typeof(DbStudio.Core.Metadata.SchemaAreaFile))]
[JsonSerializable(typeof(DbStudio.Core.Diagrams.DiagramFile))]
[JsonSerializable(typeof(SessionFile))]
internal sealed partial class WorkspaceJsonContext : JsonSerializerContext;
