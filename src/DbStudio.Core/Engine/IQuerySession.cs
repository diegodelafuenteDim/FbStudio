using System.Threading.Channels;
using DbStudio.Core.Profiles;
using DbStudio.Core.Results;
using DbStudio.Core.Sql;

namespace DbStudio.Core.Engine;

/// <summary>
/// La sesión de una pestaña de editor: una conexión y a lo sumo una transacción de escritura abierta, que hay que
/// confirmar o deshacer. Cada motor la implementa con su driver.
/// </summary>
public interface IQuerySession : IAsyncDisposable
{
    ConnectionProfile Profile { get; }

    /// <summary>La versión que informa el servidor al conectar, con el nombre del motor («PostgreSQL 18.7»); null antes de abrir.</summary>
    string? ServerVersion { get; }

    bool IsOpen { get; }
    bool InTransaction { get; }

    /// <summary>Cuánto espera una sentencia por un registro bloqueado antes de fallar.</summary>
    TimeSpan LockTimeout { get; set; }

    TransactionIsolation Isolation { get; set; }

    /// <summary>Cada sentencia que escribe se confirma sola (solo fuera de un script).</summary>
    bool AutoCommit { get; set; }

    long? TransactionId { get; }
    DateTime? TransactionStartedAt { get; }

    /// <summary>Se abrió, se confirmó o se deshizo la transacción de escritura.</summary>
    event Action? TransactionChanged;

    Task OpenAsync(CancellationToken ct = default);

    /// <summary>Si la conexión va cifrada; null si no se puede saber.</summary>
    Task<bool?> WireEncryptedAsync(CancellationToken ct = default);

    Task<QueryOutcome> ExecuteAsync(string sql, StatementInfo statement, ExecuteOptions options, Action<ColumnInfo[]> onColumns,
        ChannelWriter<object[][]> batches, CancellationToken ct = default, Action<string?, bool>? onPlan = null);

    /// <summary>Empieza un script: marca el punto al que vuelve <see cref="UndoScriptAsync"/>.</summary>
    Task BeginScriptAsync(CancellationToken ct = default);

    /// <summary>Un script se cortó por un error: deshace lo pendiente del script.</summary>
    Task<ScriptUndo> UndoScriptAsync();

    Task EndScriptAsync();
    Task CommitAsync(CancellationToken ct = default);
    Task RollbackAsync(CancellationToken ct = default);

    /// <summary>El plan sin ejecutar; <c>Explained</c> dice si el servidor lo dio en el formato detallado.</summary>
    Task<(string? Plan, bool Explained)> PlanAsync(string sql, CancellationToken ct = default);
}
