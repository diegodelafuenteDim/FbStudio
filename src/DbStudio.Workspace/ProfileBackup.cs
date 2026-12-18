using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using DbStudio.Core.Metadata;
using DbStudio.Core.Profiles;
using DbStudio.Core.Resources;

namespace DbStudio.Workspace;

/// <summary>Lo que se guarda en el archivo. Sin contraseñas, los registros van legibles; con contraseñas, todo cifrado.</summary>
public sealed record ProfileBackupFile
{
    public string Format { get; set; } = ProfileBackup.FormatName;
    public int Version { get; set; } = ProfileBackup.CurrentVersion;
    public DateTime CreatedAt { get; init; }

    /// <summary>Cuántos registros trae (se ve antes de pedir la frase).</summary>
    public int Count { get; init; }

    public List<ConnectionProfile>? Profiles { get; init; }

    /// <summary>Las áreas de cada base (por Id del registro), si se incluyeron y el archivo no va cifrado.</summary>
    public Dictionary<Guid, SchemaAreaFile>? Areas { get; init; }

    public EncryptedBackup? Encrypted { get; init; }

    [JsonIgnore]
    public bool IsEncrypted => Encrypted is not null;
}

/// <summary>El contenido cifrado y cómo se derivó la clave de la frase.</summary>
public sealed record EncryptedBackup(string Kdf, int Iterations, string Salt, string Data);

/// <summary>Lo que hay adentro: los registros y, si se incluyeron, sus contraseñas (por Id del registro).</summary>
public sealed record ProfileBackupContent
{
    public List<ConnectionProfile> Profiles { get; set; } = [];
    public Dictionary<Guid, string> Passwords { get; set; } = [];

    /// <summary>Las áreas de cada base (por Id del registro), si se incluyeron.</summary>
    public Dictionary<Guid, SchemaAreaFile> Areas { get; set; } = [];

    /// <summary>Registros que vienen sin usuario (se exportaron sin él).</summary>
    [JsonIgnore]
    public int WithoutUser => Profiles.Count(p => string.IsNullOrWhiteSpace(p.User));
}

/// <summary>Un registro del archivo, el que ya existe para la misma base (si hay) y las áreas que trae (si trae).</summary>
public sealed record ProfileImportItem(ConnectionProfile Profile, string? Password, ConnectionProfile? Existing, SchemaAreaFile? Areas = null);

/// <param name="PasswordsForgotten">Registros que cambiaron de servidor, base o usuario sin traer contraseña: la guardada se olvidó.</param>
/// <param name="KeptProtection">Registros que conservaron su protección (solo lectura, producción, cifrado) que el archivo bajaba.</param>
/// <param name="AreasImported">Bases que recibieron las áreas del archivo.</param>
/// <param name="AreasKept">Bases que ya tenían áreas (o usan un archivo compartido): se dejaron las suyas.</param>
/// <param name="AreasFailed">Bases cuyas áreas no se pudieron guardar (disco o permisos).</param>
public sealed record ProfileImportResult(int Added, int Updated, int Skipped, int Invalid, int WithPassword, int PasswordsForgotten = 0,
    int KeptProtection = 0, int AreasImported = 0, int AreasKept = 0, int AreasFailed = 0);

/// <summary>
/// Backup y restore de los registros de conexión (F-22, D-55): un archivo para guardarlos o para pasarlos a otra PC, o
/// a Linux y macOS (cada sistema guarda las contraseñas en su llavero, así que no se pueden copiar de otro modo).
/// <list type="bullet">
/// <item>Sin contraseñas: JSON legible, con o sin el usuario.</item>
/// <item>Con contraseñas: todo el contenido (registros y contraseñas) cifrado con una frase que elige el usuario, con
/// AES-256 + HMAC-SHA256 y la clave derivada por PBKDF2-SHA256. Va todo cifrado, y no solo las contraseñas, para que
/// nadie pueda cambiar el servidor de un registro en el archivo y quedarse con su contraseña.</item>
/// </list>
/// La frase no se guarda en ningún lado: sin ella el archivo no se puede abrir.
/// Cada producto escribe su formato («FbStudio.Profiles», «PgWorks.Profiles») y no importa el del otro: los registros
/// de uno son de su motor.
/// </summary>
public static partial class ProfileBackup
{
    /// <summary>El formato de FbStudio, el de siempre.</summary>
    public const string FormatName = "FbStudio.Profiles";

    /// <summary>El producto de fábrica (el de <see cref="FormatName"/>).</summary>
    public const string DefaultProduct = "FbStudio";

    private const string FormatSuffix = ".Profiles";

    /// <summary>El formato del archivo de un producto: «&lt;Nombre&gt;.Profiles».</summary>
    public static string FormatFor(string product) => product + FormatSuffix;

    /// <summary>El producto de un formato «&lt;Nombre&gt;.Profiles»; null si no tiene esa forma.</summary>
    private static string? ProductOf(string? format) => format is not null && ProductFormat().Match(format) is { Success: true } m ? m.Groups[1].Value : null;

    [System.Text.RegularExpressions.GeneratedRegex(@"^([A-Za-z][A-Za-z0-9]{0,30})\.Profiles$")]
    private static partial System.Text.RegularExpressions.Regex ProductFormat();
    public const int CurrentVersion = 1;
    public const int MinPassphraseLength = 10;

    /// <summary>Vueltas de PBKDF2-SHA256 (lo que recomienda OWASP): unos décimos de segundo por intento.</summary>
    public const int Iterations = 600_000;

    private const string Kdf = "PBKDF2-SHA256";
    private const int MinIterations = 100_000;
    private const int MaxIterations = 10_000_000;
    private const long MaxFileBytes = 5 * 1024 * 1024;
    private const string Purpose = "FbStudio.ProfilesBackup";

    /// <summary>
    /// Guarda los registros. Sin <paramref name="includeUser"/> van sin usuario (y entonces sin contraseña); con
    /// <paramref name="passphrase"/>, con sus contraseñas y todo cifrado. Con <paramref name="areas"/>, también las áreas
    /// de cada base que tenga (aunque estén en un archivo compartido: viaja el contenido, no la ruta). El archivo lleva
    /// el formato de <paramref name="product"/>.
    /// </summary>
    public static void Export(string path, IReadOnlyList<ConnectionProfile> profiles, bool includeUser, Func<Guid, string?> passwords, string? passphrase,
        Func<ConnectionProfile, SchemaAreaFile?>? areas = null, string product = DefaultProduct)
    {
        var format = FormatFor(product);
        var list = profiles.Select(p => includeUser ? p : p with { User = "" }).ToList();
        var areaFiles = areas is null
            ? []
            : profiles.Select(p => (p.Id, File: areas(p))).Where(x => x.File is { Areas.Count: > 0 }).ToDictionary(x => x.Id, x => x.File!);
        ProfileBackupFile file;
        if (passphrase is null || !includeUser)
        {
            file = new ProfileBackupFile { Format = format, CreatedAt = DateTime.UtcNow, Count = list.Count, Profiles = list, Areas = areaFiles.Count > 0 ? areaFiles : null };
        }
        else
        {
            if (passphrase.Length < MinPassphraseLength) throw new ArgumentException(string.Format(CoreStrings.BackupShortPhrase, MinPassphraseLength));
            var content = new ProfileBackupContent
            {
                Profiles = list,
                Passwords = list.Select(p => (p.Id, Password: passwords(p.Id))).Where(x => x.Password is not null)
                    .ToDictionary(x => x.Id, x => x.Password!),
                Areas = areaFiles,
            };
            var salt = RandomNumberGenerator.GetBytes(16);
            var data = Protector(passphrase, salt, Iterations).Protect(JsonSerializer.Serialize(content, WorkspaceJsonContext.Default.ProfileBackupContent));
            file = new ProfileBackupFile
            {
                Format = format, CreatedAt = DateTime.UtcNow, Count = list.Count,
                Encrypted = new EncryptedBackup(Kdf, Iterations, Convert.ToBase64String(salt), Convert.ToBase64String(data)),
            };
        }
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(file, WorkspaceJsonContext.Default.ProfileBackupFile));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>
    /// Lee el archivo (sin abrir lo cifrado): para saber cuántos registros trae y si pide la frase. Solo acepta el formato
    /// de <paramref name="product"/>; el de otro producto se rechaza diciendo de cuál es.
    /// </summary>
    public static ProfileBackupFile Read(string path, string product = DefaultProduct)
    {
        if (new FileInfo(path).Length > MaxFileBytes) throw new InvalidOperationException(CoreStrings.BackupNotOurs);
        ProfileBackupFile? file;
        try { file = JsonSerializer.Deserialize(File.ReadAllText(path), WorkspaceJsonContext.Default.ProfileBackupFile); }
        catch (JsonException) { throw new InvalidOperationException(CoreStrings.BackupNotOurs); }
        if (file is null || (file.Profiles is null && file.Encrypted is null))
            throw new InvalidOperationException(CoreStrings.BackupNotOurs);
        if (file.Format != FormatFor(product))
            throw new InvalidOperationException(ProductOf(file.Format) is { } other && !other.Equals(product, StringComparison.OrdinalIgnoreCase)
                ? string.Format(CoreStrings.BackupOtherProduct, other)
                : CoreStrings.BackupNotOurs);
        if (file.Version > CurrentVersion) throw new InvalidOperationException(string.Format(CoreStrings.BackupNewer, file.Version));
        return file;
    }

    /// <summary>Los registros del archivo; si está cifrado, con la frase (si no es la correcta, avisa).</summary>
    public static ProfileBackupContent Open(ProfileBackupFile file, string? passphrase)
    {
        if (file.Encrypted is not { } e) return new ProfileBackupContent { Profiles = file.Profiles ?? [], Areas = file.Areas ?? [] };
        if (string.IsNullOrEmpty(passphrase)) throw new InvalidOperationException(CoreStrings.BackupWrongPhrase);
        if (e.Kdf != Kdf || e.Iterations is < MinIterations or > MaxIterations) throw new InvalidOperationException(CoreStrings.BackupNotOurs);
        try
        {
            var json = Protector(passphrase, Convert.FromBase64String(e.Salt), e.Iterations).Unprotect(Convert.FromBase64String(e.Data));
            return JsonSerializer.Deserialize(json, WorkspaceJsonContext.Default.ProfileBackupContent) ?? new ProfileBackupContent();
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException)
        {
            throw new InvalidOperationException(CoreStrings.BackupWrongPhrase);
        }
    }

    /// <summary>
    /// Qué pasa con cada registro del archivo: la base ya registrada es la del mismo Id (el mismo registro, importado
    /// de nuevo) o la misma base en el mismo servidor y con el mismo usuario.
    /// </summary>
    public static IReadOnlyList<ProfileImportItem> Plan(IReadOnlyList<ConnectionProfile> existing, ProfileBackupContent content) =>
        (content.Profiles ?? []).Where(p => p is not null).Select(p => new ProfileImportItem(p, content.Passwords?.GetValueOrDefault(p.Id),
            existing.FirstOrDefault(x => x.Id == p.Id) ?? existing.FirstOrDefault(x => SameDatabase(x, p)), content.Areas?.GetValueOrDefault(p.Id))).ToList();

    // Un archivo escrito a mano puede traer nulls: se comparan como vacíos.
    private static bool SameDatabase(ConnectionProfile a, ConnectionProfile b) =>
        string.Equals(a.Host?.Trim(), b.Host?.Trim(), StringComparison.OrdinalIgnoreCase) && a.Port == b.Port
        && string.Equals(a.Database?.Trim(), b.Database?.Trim(), StringComparison.OrdinalIgnoreCase)
        && (string.IsNullOrWhiteSpace(b.User) || string.Equals(a.User?.Trim(), b.User.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Guarda los registros del plan. Los que ya existen se actualizan (conservando su Id y su contraseña si el archivo
    /// no trae otra) o se dejan como están. A los que vienen sin usuario se les pone <paramref name="user"/> y
    /// <paramref name="password"/>, si se dieron. Un archivo no puede usarse para llevar una contraseña guardada a otro
    /// servidor (si cambia el servidor, la base o el usuario y no trae contraseña, la guardada se olvida) ni para bajar
    /// protecciones: solo lectura, producción y el cifrado de la conexión se conservan (se cambian a mano en el registro).
    /// La ruta del archivo de áreas no se importa: cada PC elige el suyo (una ruta de red ajena se leería sola al conectar).
    /// Las áreas que trae el archivo (con <paramref name="areas"/>) van al archivo de esta PC de cada base que todavía no
    /// tiene; la que ya tiene áreas, o usa un archivo compartido, conserva las suyas.
    /// </summary>
    public static ProfileImportResult Apply(ProfileStore store, IReadOnlyList<ProfileImportItem> items, bool updateExisting, string? user = null, string? password = null,
        AreaStore? areas = null)
    {
        int added = 0, updated = 0, skipped = 0, invalid = 0, withPassword = 0, forgotten = 0, kept = 0, areasImported = 0, areasKept = 0, areasFailed = 0;
        var names = store.Load().Select(p => p.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        foreach (var item in items)
        {
            var p = item.Profile;
            if (string.IsNullOrWhiteSpace(p.Name) || string.IsNullOrWhiteSpace(p.Host) || string.IsNullOrWhiteSpace(p.Database) || p.Port is < 1 or > 65535)
            {
                invalid++;
                continue;
            }
            if (item.Existing is not null && !updateExisting)
            {
                skipped++;
                continue;
            }
            var secret = item.Password;
            if (string.IsNullOrWhiteSpace(p.User))
            {
                if (item.Existing is { } e) p = p with { User = e.User };
                else
                {
                    p = p with { User = user?.Trim() ?? "" };
                    secret = string.IsNullOrEmpty(password) ? null : password;
                }
            }
            var forget = false;
            if (item.Existing is { } current)
            {
                var safer = p with
                {
                    ReadOnly = p.ReadOnly || current.ReadOnly,
                    Environment = current.Environment == ProfileEnvironment.Produccion ? ProfileEnvironment.Produccion : p.Environment,
                    WireCrypt = Strength(p.WireCrypt) < Strength(current.WireCrypt) ? current.WireCrypt : p.WireCrypt,
                };
                if (safer != p) kept++;
                p = safer with { Id = current.Id, AreasFile = current.AreasFile };
                forget = secret is null && !SameTarget(current, p);
                updated++;
            }
            else
            {
                p = p with { AreasFile = null };
                if (names.Contains(p.Name))
                {
                    var n = 2;
                    while (names.Contains($"{p.Name} ({n})")) n++;
                    p = p with { Name = $"{p.Name} ({n})" };
                }
                names.Add(p.Name);
                added++;
            }
            if (secret is not null) withPassword++;
            store.Upsert(p, secret); // sin contraseña nueva se conserva la que había…
            if (forget)
            {
                store.ForgetPassword(p.Id); // …salvo que ahora apunte a otro servidor, base o usuario
                forgotten++;
            }
            if (areas is null || item.Areas is not { Areas.Count: > 0 } imported) continue;
            if (!string.IsNullOrWhiteSpace(p.AreasFile))
            {
                areasKept++; // usa un archivo compartido: no se toca
                continue;
            }
            var own = areas.Load(p);
            if (own.File.Areas.Count > 0)
            {
                areasKept++;
                continue;
            }
            try
            {
                areas.Save(areas.PathFor(p), p.Id, imported, own.Stamp, force: true);
                areasImported++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                areasFailed++;
            }
        }
        return new ProfileImportResult(added, updated, skipped, invalid, withPassword, forgotten, kept, areasImported, areasKept, areasFailed);
    }

    private static bool SameTarget(ConnectionProfile a, ConnectionProfile b) =>
        string.Equals(a.Host.Trim(), b.Host.Trim(), StringComparison.OrdinalIgnoreCase) && a.Port == b.Port
        && string.Equals(a.Database.Trim(), b.Database.Trim(), StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.User.Trim(), b.User.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Disabled &lt; Enabled &lt; Required.</summary>
    private static int Strength(WireCryptMode mode) => mode switch
    {
        WireCryptMode.Required => 2,
        WireCryptMode.Enabled => 1,
        _ => 0,
    };

    private static AesDataProtector Protector(string passphrase, byte[] salt, int iterations) =>
        new(Rfc2898DeriveBytes.Pbkdf2(passphrase, salt, iterations, HashAlgorithmName.SHA256, 32), Purpose);
}
