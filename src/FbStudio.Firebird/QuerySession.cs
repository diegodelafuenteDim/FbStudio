using System.Diagnostics;
using System.Threading.Channels;
using FbStudio.Core.Profiles;
using FbStudio.Core.Resources;
using FbStudio.Core.Results;
using FbStudio.Core.Sql;
using FirebirdSql.Data.FirebirdClient;

namespace FbStudio.Firebird;

/// <param name="Script">
/// Modo script (sin grilla, para scripts largos): no pide el plan ni las lecturas por tabla (son varias idas y vueltas
/// al servidor por sentencia) y las filas de un SELECT solo se cuentan, no se mandan a la grilla.
/// </param>
/// <param name="Parameters">Los valores de los «?» de la sentencia, en orden (null = NULL); ver <see cref="SqlParameters"/>.</param>
/// <param name="InScript">
/// Es parte de un script (con grilla o sin ella): no se aplica el autocommit, así un script corre igual en los tres
/// entornos, con sus propios COMMIT (D-120).
/// </param>
public sealed record ExecuteOptions(int MaxRows = 10_000, int BatchSize = 500, int FetchSize = 200, bool Script = false,
    IReadOnlyList<object?>? Parameters = null, bool InScript = false);

/// <summary>Qué deshizo <see cref="QuerySession.UndoScriptAsync"/> al cortarse un script por un error (D-120).</summary>
public enum ScriptUndo
{
    /// <summary>No había transacción abierta: no quedaba nada pendiente.</summary>
    Nothing,

    /// <summary>Volvió al savepoint del comienzo: lo que estaba pendiente antes del script sigue en la transacción.</summary>
    ToScriptStart,

    /// <summary>Hizo rollback de la transacción, que el script abrió (al empezar o después de su último COMMIT).</summary>
    Transaction,
}

/// <summary>
/// Una sesión por pestaña de editor: una conexión, a lo sumo una transacción de escritura abierta
/// (hay que confirmarla o deshacerla explícitamente) y una conexión lateral para leer MON$.
/// <list type="bullet">
/// <item>SELECT sin transacción abierta → transacción de solo lectura que se cierra sola.</item>
/// <item>DML/DDL/EXECUTE → abre (o reusa) la transacción de escritura y la deja abierta.</item>
/// <item>Cerrar la sesión con una transacción abierta → rollback.</item>
/// </list>
/// </summary>
public sealed class QuerySession(ConnectionProfile profile, string password) : IAsyncDisposable
{
    /// <summary>
    /// Fetches, lecturas y escrituras de página de la conexión de la pestaña, en 64 bits (D-124). Salen de la misma foto
    /// de MON$ que el detalle por tabla: no suma carga al servidor.
    /// </summary>
    private const string IoStatsSql = """
        SELECT io.MON$PAGE_FETCHES, io.MON$PAGE_READS, io.MON$PAGE_WRITES
        FROM MON$ATTACHMENTS a
        JOIN MON$IO_STATS io ON io.MON$STAT_ID = a.MON$STAT_ID
        WHERE a.MON$ATTACHMENT_ID = @att
        """;

    private const string TableStatsSql = """
        SELECT TRIM(ts.MON$TABLE_NAME), rs.MON$RECORD_IDX_READS, rs.MON$RECORD_SEQ_READS
        FROM MON$TABLE_STATS ts
        JOIN MON$RECORD_STATS rs ON rs.MON$STAT_ID = ts.MON$RECORD_STAT_ID
        JOIN MON$ATTACHMENTS a ON a.MON$STAT_ID = ts.MON$STAT_ID
        WHERE a.MON$ATTACHMENT_ID = @att
        """;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private FbConnection? _connection;
    private FbConnection? _monitor;
    private FbTransaction? _tx;
    private long _attachmentId;

    /// <summary>Savepoint que marca un script al empezar con una transacción ya abierta (D-120).</summary>
    private const string ScriptSavepoint = "FBSTUDIO_SCRIPT";

    /// <summary>La transacción en la que se marcó <see cref="ScriptSavepoint"/>; null si no se marcó.</summary>
    private FbTransaction? _scriptTx;

    public ConnectionProfile Profile { get; } = profile;
    public string? ServerVersion { get; private set; }
    public bool IsOpen => _connection is not null;

    /// <summary>Si la conexión va cifrada (la abre si hace falta); null si el servidor no lo dice. Sin transacción abierta.</summary>
    public async Task<bool?> WireEncryptedAsync(CancellationToken ct = default)
    {
        await OpenAsync(ct);
        if (_tx is not null) return null; // una sola transacción por conexión
        await _gate.WaitAsync(ct);
        try { return await ServerProbe.WireEncryptedAsync(_connection!, ct); }
        finally { _gate.Release(); }
    }
    public bool InTransaction => _tx is not null;

    /// <summary>Espera máxima ante un registro bloqueado; vale para la próxima transacción de escritura que se abra.</summary>
    public TimeSpan LockTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Aislamiento de la próxima transacción de escritura (D-84). En producción no se usa: siempre read committed,
    /// aunque la pantalla pida otro (la sesión no confía en eso).
    /// </summary>
    public TransactionIsolation Isolation { get; set; } = TransactionIsolation.ReadCommitted;

    /// <summary>Confirmar cada sentencia que escribe al terminar bien (D-84). En producción se ignora: Commit explícito.</summary>
    public bool AutoCommit { get; set; }

    /// <summary>Número de la transacción de escritura abierta (para saber quién tiene un registro bloqueado).</summary>
    public long? TransactionId { get; private set; }

    /// <summary>Desde cuándo está abierta la transacción de escritura (UTC); null si no hay.</summary>
    public DateTime? TransactionStartedAt { get; private set; }

    /// <summary>Se dispara cuando se abre o se cierra la transacción de escritura.</summary>
    public event Action? TransactionChanged;

    public async Task OpenAsync(CancellationToken ct = default)
    {
        if (_connection is not null) return;
        var connection = FbConnectionFactory.Create(Profile, password);
        try
        {
            await connection.OpenAsync(ct);
            await using var tx = await connection.BeginTransactionAsync(Transactions.ReadOnly, ct);
            await using var cmd = new FbCommand("SELECT CURRENT_CONNECTION FROM RDB$DATABASE", connection, tx);
            _attachmentId = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
            await tx.CommitAsync(ct);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
        ServerVersion = connection.ServerVersion;
        _connection = connection;
    }

    public async Task<QueryOutcome> ExecuteAsync(
        string sql,
        StatementInfo statement,
        ExecuteOptions options,
        Action<ColumnInfo[]> onColumns,
        ChannelWriter<object[][]> batches,
        CancellationToken ct = default,
        Action<string?, bool>? onPlan = null)
    {
        var outcome = new QueryOutcome();
        var total = Stopwatch.StartNew();
        long cancelRequestedAt = 0;
        using var reg = ct.Register(() => Interlocked.CompareExchange(ref cancelRequestedAt, Stopwatch.GetTimestamp(), 0));
        var startedTxHere = false;

        // Defensa en profundidad: la UI ya evaluó SafetyPolicy, pero la sesión no confía en eso (ni en la clasificación
        // que le pasan: la rehace con el texto que va a mandar).
        var classified = StatementClassifier.Classify(sql);
        if (classified.Kind == StatementKind.Isql)
        {
            // Una orden de isql no es SQL: el script la resuelve antes y nunca llega acá (D-120).
            batches.TryComplete();
            outcome.Error = string.Format(CoreStrings.IsqlNotSent, classified.Keyword);
            return outcome;
        }
        if (classified.Modifies && !statement.Modifies) statement = classified;
        if (Profile.ReadOnly && (statement.Modifies || classified.ChangesSequences))
        {
            batches.TryComplete();
            outcome.Error = string.Format(CoreStrings.ProfileIsReadOnly, Profile.Name);
            return outcome;
        }

        await _gate.WaitAsync(ct);
        try
        {
            await OpenAsync(ct);
            var connection = _connection!;

            if (statement.Kind == StatementKind.Transaction && statement.Keyword is "COMMIT" or "ROLLBACK" or "SET TRANSACTION")
            {
                if (statement.Keyword == "COMMIT") await CommitCoreAsync(ct);
                else if (statement.Keyword == "ROLLBACK") await RollbackCoreAsync();
                return outcome;
            }
            // SAVEPOINT, RELEASE SAVEPOINT y ROLLBACK TO SAVEPOINT van al servidor dentro de la transacción de escritura;
            // un SAVEPOINT la abre si no hay una (en una de solo lectura se perdería enseguida).
            var opensWriteTx = statement.Modifies || statement.Keyword == "SAVEPOINT";

            var before = options.Script ? null : await SnapshotAsync(ct);

            FbTransaction tx;
            var readOnlyTx = false;
            if (_tx is not null) tx = _tx;
            else if (opensWriteTx)
            {
                _tx = tx = await connection.BeginTransactionAsync(
                    Transactions.ReadWrite(LockTimeout, Profile.IsProduction ? TransactionIsolation.ReadCommitted : Isolation), ct);
                TransactionStartedAt = DateTime.UtcNow;
                await using (var id = new FbCommand("SELECT CURRENT_TRANSACTION FROM RDB$DATABASE", connection, tx))
                    TransactionId = Convert.ToInt64(await id.ExecuteScalarAsync(ct));
                startedTxHere = true;
                TransactionChanged?.Invoke();
            }
            else
            {
                tx = await connection.BeginTransactionAsync(Transactions.ReadOnly, ct);
                readOnlyTx = true;
            }

            try
            {
                await using var cmd = new FbCommand(sql, connection, tx) { FetchSize = options.FetchSize };
                AddParameters(cmd, options.Parameters);
                var sw = Stopwatch.StartNew();
                await cmd.PrepareAsync(ct);
                outcome.PrepareTime = sw.Elapsed;
                if (!options.Script)
                {
                    (outcome.Plan, outcome.PlanIsExplained) = await QueryPlans.ReadAsync(cmd, ct);
                    onPlan?.Invoke(outcome.Plan, outcome.PlanIsExplained); // antes de ejecutar: sirve para avisar de una lectura completa
                }

                sw.Restart();
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    if (reader.FieldCount > 0 && options.Script) await CountRowsOnlyAsync(reader, outcome, options, ct);
                    else if (reader.FieldCount > 0) await StreamRowsAsync(reader, outcome, options, onColumns, batches, sw, ct);
                    else outcome.RecordsAffected = reader.RecordsAffected; // en un SELECT no tiene sentido
                }
                if (readOnlyTx) await tx.CommitAsync(CancellationToken.None);
                var openedHere = startedTxHere;
                startedTxHere = false; // salió bien: la transacción de escritura queda abierta a propósito…
                // …salvo con autocommit, si esta sentencia la abrió: se confirma ya (si el commit falla, se deshace y sale
                // el error). En un script no (D-120), y tampoco se confirma lo que dejó abierto un script.
                if (AutoCommit && openedHere && !options.InScript && statement.Modifies && !Profile.IsProduction && _tx is not null)
                {
                    try
                    {
                        await CommitCoreAsync(ct);
                        outcome.AutoCommitted = true;
                    }
                    catch (FbException)
                    {
                        await RollbackCoreAsync();
                        throw;
                    }
                }
            }
            finally
            {
                if (readOnlyTx) await tx.DisposeAsync(); // si no se confirmó, esto hace rollback
            }

            if (before is not null)
            {
                // Las estadísticas nunca tumban la ejecución: si no se pudieron leer, quedan sin datos (D-124).
                var after = await SnapshotAsync(CancellationToken.None);
                if (before.TablesRead && after.TablesRead) outcome.Reads = Diff(before, after);
                if (before.Totals is { } b && after.Totals is { } a)
                {
                    outcome.Fetches = a.Fetches - b.Fetches;
                    outcome.PageReads = a.Reads - b.Reads;
                    outcome.PageWrites = a.Writes - b.Writes;
                }
                outcome.ServerStatsMissing = outcome.Fetches is null || !(before.TablesRead && after.TablesRead);
            }
        }
        catch (Exception ex) when (IsCancellation(ex, ct))
        {
            outcome.Cancelled = true;
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            // No la canceló esta pestaña: la cancelaron desde otra conexión (el monitoreo u otra herramienta).
            outcome.Cancelled = true;
            outcome.Error = string.Format(Core.Resources.CoreStrings.CancelledFromOutside, ex.InnerException?.Message ?? ex.Message);
        }
        catch (FbException ex)
        {
            outcome.Error = ex.Message;
            outcome.ErrorCode = ex.ErrorCode;
        }
        finally
        {
            // Si esta ejecución abrió la transacción de escritura y falló o se canceló, no se deja colgada.
            if (startedTxHere) await RollbackCoreAsync();
            outcome.TransactionOpen = InTransaction;
            var requested = Interlocked.Read(ref cancelRequestedAt);
            if (requested != 0) outcome.CancelLatency = Stopwatch.GetElapsedTime(requested);
            outcome.TotalTime = total.Elapsed;
            batches.TryComplete();
            _gate.Release();
        }
        return outcome;
    }

    /// <summary>Los valores de los «?», en orden (FirebirdClient los toma por posición si no tienen nombre).</summary>
    private static void AddParameters(FbCommand cmd, IReadOnlyList<object?>? values)
    {
        if (values is null) return;
        foreach (var value in values) cmd.Parameters.Add(new FbParameter { Value = value ?? DBNull.Value });
    }

    /// <summary>
    /// Al empezar un script (D-120): si ya hay una transacción de escritura abierta, marca un savepoint, así un corte por
    /// error deshace solo lo del script y no lo que estaba pendiente de antes.
    /// </summary>
    public async Task BeginScriptAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _scriptTx = null;
            if (_tx is null) return;
            await using var cmd = new FbCommand($"SAVEPOINT {ScriptSavepoint}", _connection, _tx);
            await cmd.ExecuteNonQueryAsync(ct);
            _scriptTx = _tx;
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Un script se cortó por un error (D-120): deshace lo que hizo desde su último COMMIT. Si sigue en la transacción
    /// que ya estaba abierta al empezar, vuelve al savepoint; si no, hace rollback de la transacción (la abrió el script).
    /// </summary>
    public async Task<ScriptUndo> UndoScriptAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_tx is null) return ScriptUndo.Nothing;
            if (_tx == _scriptTx)
            {
                await using var cmd = new FbCommand($"ROLLBACK TO SAVEPOINT {ScriptSavepoint}", _connection, _tx);
                await cmd.ExecuteNonQueryAsync();
                return ScriptUndo.ToScriptStart;
            }
            await RollbackCoreAsync();
            return ScriptUndo.Transaction;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Al terminar un script, de la forma que sea: suelta el savepoint del comienzo si sigue en esa transacción.</summary>
    public async Task EndScriptAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_tx is not null && _tx == _scriptTx)
            {
                try
                {
                    await using var cmd = new FbCommand($"RELEASE SAVEPOINT {ScriptSavepoint} ONLY", _connection, _tx);
                    await cmd.ExecuteNonQueryAsync();
                }
                catch (FbException) { /* si la conexión se cortó, el savepoint se va con la transacción */ }
            }
            _scriptTx = null;
        }
        finally { _gate.Release(); }
    }

    public async Task CommitAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { await CommitCoreAsync(ct); }
        finally { _gate.Release(); }
    }

    public async Task RollbackAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { await RollbackCoreAsync(); }
        finally { _gate.Release(); }
    }

    private async Task CommitCoreAsync(CancellationToken ct)
    {
        if (_tx is null) return;
        await _tx.CommitAsync(ct);
        await _tx.DisposeAsync();
        _tx = null;
        TransactionId = null;
        TransactionStartedAt = null;
        TransactionChanged?.Invoke();
    }

    private async Task RollbackCoreAsync()
    {
        if (_tx is null) return;
        try { await _tx.RollbackAsync(CancellationToken.None); }
        finally
        {
            await _tx.DisposeAsync();
            _tx = null;
            TransactionId = null;
            TransactionStartedAt = null;
            TransactionChanged?.Invoke();
        }
    }

    /// <summary>
    /// Cuenta las filas de un SELECT (<c>SELECT COUNT(*) FROM (…)</c>) con una conexión aparte, de solo lectura: para
    /// mostrar el avance de una exportación. Devuelve null si no se puede contar (CTE, sentencia rara, error).
    /// </summary>
    public static async Task<long?> CountRowsAsync(ConnectionProfile profile, string password, string select, CancellationToken ct = default,
        IReadOnlyList<object?>? parameters = null)
    {
        try
        {
            await using var connection = FbConnectionFactory.Create(profile, password, "conteo");
            await connection.OpenAsync(ct);
            await using var tx = await connection.BeginTransactionAsync(Transactions.ReadOnly, ct);
            await using var cmd = new FbCommand($"SELECT COUNT(*) FROM ({select.Trim().TrimEnd(';')})", connection, tx);
            AddParameters(cmd, parameters);
            var count = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct));
            await tx.CommitAsync(ct);
            return count;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private static async Task StreamRowsAsync(FbDataReader reader, QueryOutcome outcome, ExecuteOptions options,
        Action<ColumnInfo[]> onColumns, ChannelWriter<object[][]> batches, Stopwatch sinceExecute, CancellationToken ct)
    {
        var columns = Enumerable.Range(0, reader.FieldCount)
            .Select(i => new ColumnInfo(i, reader.GetName(i), reader.GetDataTypeName(i)))
            .ToArray();
        outcome.Columns = columns;
        onColumns(columns);

        var batch = new List<object[]>(options.BatchSize);
        var flush = Stopwatch.StartNew();
        try
        {
            while (outcome.RowsFetched < options.MaxRows && await reader.ReadAsync(ct))
            {
                if (outcome.RowsFetched == 0) outcome.FirstRowTime = sinceExecute.Elapsed;
                var values = new object[columns.Length];
                reader.GetValues(values);
                batch.Add(values);
                outcome.RowsFetched++;

                // Lotes por tamaño o cada 100 ms, así las primeras filas aparecen enseguida.
                if (batch.Count >= options.BatchSize || flush.ElapsedMilliseconds >= 100)
                {
                    await batches.WriteAsync([.. batch], ct);
                    batch.Clear();
                    flush.Restart();
                }
            }
            outcome.LimitReached = outcome.RowsFetched >= options.MaxRows;
        }
        finally
        {
            if (batch.Count > 0) batches.TryWrite([.. batch]);
        }
    }

    /// <summary>Modo script: un SELECT se ejecuta y se cuentan sus filas (hasta el límite), sin armarlas para la grilla.</summary>
    private static async Task CountRowsOnlyAsync(FbDataReader reader, QueryOutcome outcome, ExecuteOptions options, CancellationToken ct)
    {
        outcome.Columns = Enumerable.Range(0, reader.FieldCount)
            .Select(i => new ColumnInfo(i, reader.GetName(i), reader.GetDataTypeName(i)))
            .ToArray();
        while (outcome.RowsFetched < options.MaxRows && await reader.ReadAsync(ct)) outcome.RowsFetched++;
        outcome.LimitReached = outcome.RowsFetched >= options.MaxRows;
    }

    private static bool IsCancellation(Exception ex, CancellationToken ct) =>
        ct.IsCancellationRequested && (ex is OperationCanceledException
            || ex is FbException { ErrorCode: 335544794 } // isc_cancelled
            || ex.InnerException is not null && IsCancellation(ex.InnerException, ct));

    /// <summary>
    /// El plan de una sentencia sin ejecutarla: solo se prepara (no trae filas ni cambia nada). En la transacción abierta
    /// si hay una; si no, en una de solo lectura que se descarta.
    /// </summary>
    public async Task<(string? Plan, bool Explained)> PlanAsync(string sql, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await OpenAsync(ct);
            var own = _tx is null;
            var tx = _tx ?? await _connection!.BeginTransactionAsync(Transactions.ReadOnly, ct);
            try
            {
                await using var cmd = new FbCommand(sql, _connection, tx);
                await cmd.PrepareAsync(ct);
                return await QueryPlans.ReadAsync(cmd, ct);
            }
            finally
            {
                if (own) await tx.DisposeAsync(); // sin confirmar: se deshace (no había nada)
            }
        }
        finally { _gate.Release(); }
    }

    /// <summary>Totales de la conexión de la pestaña desde que se abrió (BIGINT de MON$IO_STATS).</summary>
    internal sealed record IoTotals(long Fetches, long Reads, long Writes);

    /// <param name="TablesRead">Se pudo leer el detalle por tabla.</param>
    /// <param name="Totals">null si no se pudieron leer los totales.</param>
    private sealed record Counters(Dictionary<string, long> Seq, Dictionary<string, long> Idx, bool TablesRead, IoTotals? Totals);

    /// <summary>
    /// Para las pruebas: reemplaza la lectura de los totales (simular un servidor con contadores de más de 32 bits, o
    /// uno que falla al darlos). null = se leen de MON$IO_STATS.
    /// </summary>
    internal Func<IoTotals?>? TotalsForTests { get; set; }

    /// <summary>
    /// Totales y detalle por tabla de la conexión de la pestaña, leídos desde una conexión lateral (así no choca con la
    /// transacción abierta del editor) en una sola foto de MON$. Nunca falla (salvo que cancelen): lo que no se puede
    /// leer queda sin datos (D-124). Antes los totales salían de FbDatabaseInfo, que en FirebirdClient 10.3.4 los
    /// convierte a Int32 y da OverflowException cuando el servidor ya contó más de 2.147 millones.
    /// </summary>
    private async Task<Counters> SnapshotAsync(CancellationToken ct)
    {
        var seq = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var idx = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var tablesRead = false;
        IoTotals? totals = null;
        try
        {
            if (_monitor is null)
            {
                var monitor = FbConnectionFactory.Create(Profile, password, "monitor");
                await monitor.OpenAsync(ct);
                _monitor = monitor;
            }
            await using var tx = await _monitor.BeginTransactionAsync(Transactions.Snapshot, ct);
            try
            {
                if (TotalsForTests is { } fake)
                {
                    totals = fake();
                }
                else
                {
                    await using var io = new FbCommand(IoStatsSql, _monitor, tx);
                    io.Parameters.Add("@att", _attachmentId);
                    await using var r = await io.ExecuteReaderAsync(ct);
                    if (await r.ReadAsync(ct))
                        totals = new IoTotals(Convert.ToInt64(r.GetValue(0)), Convert.ToInt64(r.GetValue(1)), Convert.ToInt64(r.GetValue(2)));
                }
            }
            catch (Exception ex) when (!IsCancellation(ex, ct)) { totals = null; }

            await using (var cmd = new FbCommand(TableStatsSql, _monitor, tx))
            {
                cmd.Parameters.Add("@att", _attachmentId);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    idx[reader.GetString(0)] = reader.GetInt64(1);
                    seq[reader.GetString(0)] = reader.GetInt64(2);
                }
                tablesRead = true;
            }
            await tx.CommitAsync(ct);
        }
        catch (Exception ex) when (!IsCancellation(ex, ct))
        {
            // Sin permiso, o la conexión lateral se cortó: se vuelve a abrir la próxima vez.
            if (_monitor is { } broken)
            {
                _monitor = null;
                try { await broken.DisposeAsync(); } catch (Exception) { }
            }
        }
        return new Counters(seq, idx, tablesRead, totals);
    }

    private static List<TableReads> Diff(Counters before, Counters after) =>
        after.Seq.Keys.Union(after.Idx.Keys)
            .Where(t => !t.StartsWith("RDB$", StringComparison.Ordinal) && !t.StartsWith("MON$", StringComparison.Ordinal))
            .Select(t => new TableReads(t,
                after.Idx.GetValueOrDefault(t) - before.Idx.GetValueOrDefault(t),
                after.Seq.GetValueOrDefault(t) - before.Seq.GetValueOrDefault(t)))
            .Where(r => r.Indexed != 0 || r.NonIndexed != 0)
            .OrderByDescending(r => r.Indexed + r.NonIndexed)
            .ToList();

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            // Si la conexión ya no existe (la cortaron desde el monitoreo, se cayó el servidor), cerrar igual.
            try { await RollbackCoreAsync(); } catch (Exception) { _tx = null; TransactionId = null; TransactionStartedAt = null; }
            try { if (_connection is not null) await _connection.DisposeAsync(); } catch (Exception) { }
            try { if (_monitor is not null) await _monitor.DisposeAsync(); } catch (Exception) { }
            _connection = _monitor = null;
        }
        finally
        {
            _gate.Release();
        }
    }
}
