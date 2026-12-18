using DbStudio.Core.Sql;
using DbStudio.Core;
using DbStudio.Core.Security;
using DbStudio.Firebird.Sql;

namespace DbStudio.Firebird.Security;

/// <summary>
/// El SQL de usuarios, roles y permisos de Firebird 3 (F-28). La contraseña va en <see cref="SecurityStatement.Sql"/>
/// y nunca en <see cref="SecurityStatement.Shown"/>, que es lo que se muestra y se anota.
/// </summary>
public static class SecurityScript
{
    public const string HiddenPassword = "'********'";

    /// <summary>Las letras de permisos que se manejan, en el orden en que se escriben.</summary>
    public const string Privileges = "SIUDRXG";

    /// <summary>Qué permisos tienen sentido para cada tipo de objeto.</summary>
    public static string Applicable(GrantObjectKind kind) => kind switch
    {
        GrantObjectKind.Table => "SIUDR",
        GrantObjectKind.View => "SIUD",
        GrantObjectKind.Procedure or GrantObjectKind.Function or GrantObjectKind.Package => "X",
        GrantObjectKind.Generator or GrantObjectKind.Exception => "G",
        _ => "",
    };

    public static string PrivilegeName(char privilege) => privilege switch
    {
        'S' => "SELECT",
        'I' => "INSERT",
        'U' => "UPDATE",
        'D' => "DELETE",
        'R' => "REFERENCES",
        'X' => "EXECUTE",
        'G' => "USAGE",
        _ => throw new ArgumentOutOfRangeException(nameof(privilege), privilege, null),
    };

    public static string Grantee(GranteeKind kind, string name) => kind switch
    {
        GranteeKind.User => FirebirdNames.Quote(name),
        GranteeKind.Role => "ROLE " + FirebirdNames.Quote(name),
        GranteeKind.Procedure => "PROCEDURE " + FirebirdNames.Quote(name),
        GranteeKind.Function => "FUNCTION " + FirebirdNames.Quote(name),
        GranteeKind.Package => "PACKAGE " + FirebirdNames.Quote(name),
        GranteeKind.Trigger => "TRIGGER " + FirebirdNames.Quote(name),
        GranteeKind.View => "VIEW " + FirebirdNames.Quote(name),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static string Object(GrantObjectKind kind, string name) => kind switch
    {
        GrantObjectKind.Table or GrantObjectKind.View => FirebirdNames.Quote(name),
        GrantObjectKind.Procedure => "PROCEDURE " + FirebirdNames.Quote(name),
        GrantObjectKind.Function => "FUNCTION " + FirebirdNames.Quote(name),
        GrantObjectKind.Package => "PACKAGE " + FirebirdNames.Quote(name),
        GrantObjectKind.Generator => "GENERATOR " + FirebirdNames.Quote(name),
        GrantObjectKind.Exception => "EXCEPTION " + FirebirdNames.Quote(name),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>
    /// Los GRANT y REVOKE para que <paramref name="grantee"/> pase de lo que tiene sobre el objeto (<paramref name="current"/>:
    /// sus permisos de toda la tabla, sin los de algunas columnas) a <paramref name="wanted"/>. «Con GRANT OPTION» vale para
    /// todos los permisos de la fila. Lo que dio otro usuario se quita con GRANTED BY (eso lo puede hacer un administrador).
    /// Primero los REVOKE, después los GRANT.
    /// </summary>
    public static IReadOnlyList<SecurityStatement> Changes(GranteeKind granteeKind, string grantee, GrantObjectKind objectKind, string obj,
        IReadOnlyCollection<DbGrant> current, string wanted, bool grantOption, string currentUser)
    {
        var has = current.Where(g => g.Field is null).ToList();
        var target = Privileges.Where(p => wanted.Contains(p) && Applicable(objectKind).Contains(p)).ToList();
        var on = Object(objectKind, obj);
        var to = Grantee(granteeKind, grantee);
        var statements = new List<SecurityStatement>();

        string List(IEnumerable<char> privileges) => string.Join(", ", privileges.Distinct().OrderBy(p => Privileges.IndexOf(p)).Select(PrivilegeName));
        string By(string grantor) => string.Equals(grantor, currentUser, StringComparison.OrdinalIgnoreCase) ? "" : " GRANTED BY " + FirebirdNames.Quote(grantor);

        foreach (var group in has.Where(g => !target.Contains(g.Privilege)).GroupBy(g => g.Grantor))
            statements.Add(new($"REVOKE {List(group.Select(g => g.Privilege))} ON {on} FROM {to}{By(group.Key)}"));
        if (!grantOption)
        {
            foreach (var group in has.Where(g => target.Contains(g.Privilege) && g.GrantOption).GroupBy(g => g.Grantor))
                statements.Add(new($"REVOKE GRANT OPTION FOR {List(group.Select(g => g.Privilege))} ON {on} FROM {to}{By(group.Key)}"));
        }
        var grant = target.Where(p => !has.Any(g => g.Privilege == p) || (grantOption && !has.Any(g => g.Privilege == p && g.GrantOption))).ToList();
        if (grant.Count > 0) statements.Add(new($"GRANT {List(grant)} ON {on} TO {to}{(grantOption ? " WITH GRANT OPTION" : "")}"));
        return statements;
    }

    /// <summary>Una clase de objetos para los permisos de estructura (DDL) de Firebird 3: cómo la guarda y cómo se escribe.</summary>
    /// <param name="OnlyAlter">La base: solo ALTER DATABASE (no se crea ni se borra con un permiso).</param>
    public sealed record DdlClass(string Name, string Sql, bool OnlyAlter = false);

    /// <summary>Las clases de objetos que reciben permisos de estructura, en el orden en que se muestran.</summary>
    public static IReadOnlyList<DdlClass> DdlClasses { get; } =
    [
        new("SQL$TABLES", "TABLE"), new("SQL$VIEWS", "VIEW"), new("SQL$PROCEDURES", "PROCEDURE"), new("SQL$FUNCTIONS", "FUNCTION"),
        new("SQL$PACKAGES", "PACKAGE"), new("SQL$GENERATORS", "GENERATOR"), new("SQL$DOMAINS", "DOMAIN"), new("SQL$EXCEPTIONS", "EXCEPTION"),
        new("SQL$ROLES", "ROLE"), new("SQL$CHARSETS", "CHARACTER SET"), new("SQL$COLLATIONS", "COLLATION"), new("SQL$FILTERS", "FILTER"),
        new("SQL$DATABASE", "DATABASE", OnlyAlter: true),
    ];

    /// <summary>Las letras de los permisos de estructura: C crear, L modificar cualquiera, O borrar cualquiera.</summary>
    public const string DdlPrivileges = "CLO";

    /// <summary>«CREATE TABLE», «ALTER ANY PROCEDURE», «DROP ANY DOMAIN», «ALTER DATABASE».</summary>
    public static string DdlPrivilegeName(char privilege, DdlClass cls) => privilege switch
    {
        'C' => $"CREATE {cls.Sql}",
        'L' => cls.OnlyAlter ? "ALTER DATABASE" : $"ALTER ANY {cls.Sql}",
        'O' => $"DROP ANY {cls.Sql}",
        _ => throw new ArgumentOutOfRangeException(nameof(privilege), privilege, null),
    };

    /// <summary>
    /// Los GRANT y REVOKE de los permisos de estructura de una clase: de lo que tiene (<paramref name="current"/>) a
    /// <paramref name="wanted"/> («C», «LO»…). Una sentencia por permiso (Firebird no junta varios de estructura en una).
    /// Lo que dio otro usuario se quita con GRANTED BY.
    /// </summary>
    public static IReadOnlyList<SecurityStatement> DdlChanges(GranteeKind granteeKind, string grantee, DdlClass cls,
        IReadOnlyCollection<DbGrant> current, string wanted, bool grantOption, string currentUser)
    {
        var applicable = cls.OnlyAlter ? "L" : DdlPrivileges;
        var target = DdlPrivileges.Where(p => wanted.Contains(p) && applicable.Contains(p)).ToList();
        var to = Grantee(granteeKind, grantee);
        string By(string grantor) => string.Equals(grantor, currentUser, StringComparison.OrdinalIgnoreCase) ? "" : " GRANTED BY " + FirebirdNames.Quote(grantor);
        var statements = new List<SecurityStatement>();
        foreach (var g in current.Where(g => !target.Contains(g.Privilege)))
            statements.Add(new($"REVOKE {DdlPrivilegeName(g.Privilege, cls)} FROM {to}{By(g.Grantor)}"));
        if (!grantOption)
            foreach (var g in current.Where(g => target.Contains(g.Privilege) && g.GrantOption))
                statements.Add(new($"REVOKE GRANT OPTION FOR {DdlPrivilegeName(g.Privilege, cls)} FROM {to}{By(g.Grantor)}"));
        foreach (var p in target.Where(p => !current.Any(g => g.Privilege == p) || (grantOption && !current.Any(g => g.Privilege == p && g.GrantOption))))
            statements.Add(new($"GRANT {DdlPrivilegeName(p, cls)} TO {to}{(grantOption ? " WITH GRANT OPTION" : "")}"));
        return statements;
    }

    /// <summary>
    /// El nombre como lo va a guardar Firebird: uno común («pepe») va en mayúsculas, como si se escribiera sin comillas
    /// (si no, quedaría un usuario «pepe» que solo entra escribiéndolo entre comillas). Con espacios u otros signos se
    /// respeta tal cual.
    /// </summary>
    public static string StoredName(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length > 0 && char.IsAsciiLetter(trimmed[0]) && trimmed.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '$')
            ? trimmed.ToUpperInvariant()
            : trimmed;
    }

    public static SecurityStatement GrantRole(string role, string user) => new($"GRANT {FirebirdNames.Quote(role)} TO {FirebirdNames.Quote(user)}");

    public static SecurityStatement RevokeRole(string role, string user, string grantor, string currentUser) =>
        new($"REVOKE {FirebirdNames.Quote(role)} FROM {FirebirdNames.Quote(user)}"
            + (string.Equals(grantor, currentUser, StringComparison.OrdinalIgnoreCase) ? "" : " GRANTED BY " + FirebirdNames.Quote(grantor)));

    public static SecurityStatement CreateRole(string name) => new($"CREATE ROLE {FirebirdNames.Quote(name)}");

    public static SecurityStatement DropRole(string name) => new($"DROP ROLE {FirebirdNames.Quote(name)}");

    /// <summary>CREATE USER con todo lo pedido; el comentario va aparte (COMMENT ON USER).</summary>
    public static IReadOnlyList<SecurityStatement> CreateUser(UserEdit user)
    {
        if (string.IsNullOrEmpty(user.Password)) throw new ArgumentException("Falta la contraseña", nameof(user));
        var options = UserOptions(user.FirstName, user.MiddleName, user.LastName, user.Admin, user.Active, user.Plugin);
        var head = $"CREATE USER {FirebirdNames.Quote(user.Name)} PASSWORD ";
        List<SecurityStatement> statements = [new(head + SqlIdentifier.Literal(user.Password) + options, head + HiddenPassword + options, user.Password)];
        if (!string.IsNullOrWhiteSpace(user.Description)) statements.Add(Comment(user.Name, user.Description));
        return statements;
    }

    /// <summary>ALTER USER solo con lo que cambió (nada si no cambió nada); el comentario va aparte.</summary>
    public static IReadOnlyList<SecurityStatement> AlterUser(DbUser before, UserEdit after)
    {
        var statements = new List<SecurityStatement>();
        static bool Changed(string? a, string? b) => (a ?? "").Trim() != (b ?? "").Trim();
        var parts = new List<string>();
        if (Changed(before.FirstName, after.FirstName)) parts.Add("FIRSTNAME " + SqlIdentifier.Literal(after.FirstName?.Trim() ?? ""));
        if (Changed(before.MiddleName, after.MiddleName)) parts.Add("MIDDLENAME " + SqlIdentifier.Literal(after.MiddleName?.Trim() ?? ""));
        if (Changed(before.LastName, after.LastName)) parts.Add("LASTNAME " + SqlIdentifier.Literal(after.LastName?.Trim() ?? ""));
        if (before.Admin != after.Admin) parts.Add(after.Admin ? "GRANT ADMIN ROLE" : "REVOKE ADMIN ROLE");
        if (before.Active != after.Active) parts.Add(after.Active ? "ACTIVE" : "INACTIVE");
        var plugin = Plugin(before.Plugin);
        var head = $"ALTER USER {FirebirdNames.Quote(before.Name)}";
        var rest = (parts.Count > 0 ? " " + string.Join(" ", parts) : "") + plugin;
        if (!string.IsNullOrEmpty(after.Password))
            statements.Add(new($"{head} PASSWORD {SqlIdentifier.Literal(after.Password)}{rest}", $"{head} PASSWORD {HiddenPassword}{rest}", after.Password));
        else if (parts.Count > 0)
            statements.Add(new(head + rest));
        if (Changed(before.Description, after.Description)) statements.Add(Comment(before.Name, after.Description));
        return statements;
    }

    public static SecurityStatement DropUser(DbUser user) => new($"DROP USER {FirebirdNames.Quote(user.Name)}{Plugin(user.Plugin)}");

    private static SecurityStatement Comment(string user, string? description) =>
        new($"COMMENT ON USER {FirebirdNames.Quote(user)} IS {(string.IsNullOrWhiteSpace(description) ? "NULL" : SqlIdentifier.Literal(description.Trim()))}");

    private static string UserOptions(string? first, string? middle, string? last, bool admin, bool active, string? plugin) =>
        (string.IsNullOrWhiteSpace(first) ? "" : " FIRSTNAME " + SqlIdentifier.Literal(first.Trim()))
        + (string.IsNullOrWhiteSpace(middle) ? "" : " MIDDLENAME " + SqlIdentifier.Literal(middle.Trim()))
        + (string.IsNullOrWhiteSpace(last) ? "" : " LASTNAME " + SqlIdentifier.Literal(last.Trim()))
        + (admin ? " GRANT ADMIN ROLE" : "")
        + (active ? "" : " INACTIVE")
        + Plugin(plugin);

    // Los nombres de plugin se escriben como están (Srp, Legacy_UserManager): entre comillas solo si tienen algo raro.
    private static string Plugin(string? plugin) =>
        string.IsNullOrWhiteSpace(plugin) ? ""
        : " USING PLUGIN " + (plugin.Trim().All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? plugin.Trim() : FirebirdNames.Quote(plugin.Trim()));
}
