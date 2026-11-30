using System.Globalization;
using System.Security;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using Microsoft.Data.Sqlite;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>
/// Durable SQLite journal. Every write runs in its own transaction and is read back after commit.
/// A failed or unverifiable write raises <see cref="JournalUnavailableException"/> so callers must
/// stop before mutating user files. This class does not move files.
/// </summary>
public sealed class SqliteJournal(string databasePath, IClock clock)
    : IOperationJournal, IJournalHistoryReader, IDisposable
{
    private const int SchemaVersion = 3;
    private const int BusyTimeoutMilliseconds = 5_000;
    private const string OperationColumns = """
        operation_id, run_id, sequence, original_path, destination_path, source_volume_id,
        source_file_id, source_length, source_last_write_utc, sha256, matched_rule, status,
        created_utc, updated_utc, error_code, error_message
        """;
    private const string RunColumns = """
        run_id, source_root, destination_root, conflict_policy, status, created_utc, updated_utc,
        error_code, error_message, undo_of_run_id
        """;
    private readonly string fullPath = ValidatePath(databasePath);
    private readonly SemaphoreSlim gate = new(1, 1);
    private bool initialized;

    public Task InitializeAsync(CancellationToken cancellationToken) => InitializeCoreAsync(cancellationToken);

    public async Task<JournalRun> BeginRunAsync(NewJournalRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        var validation = JournalRules.Validate(run);
        if (validation is not null) throw new ArgumentException(validation, nameof(run));
        var now = clock.UtcNow.ToUniversalTime();
        var record = new JournalRun(run.RunId, run.SourceRoot, run.DestinationRoot, run.ConflictPolicy,
            JournalRunStatus.Running, now, now, null, null, run.UndoOfRunId);
        return await WriteAsync(
            async (connection, transaction, token) =>
            {
                await ExecuteAsync(connection, transaction, """
                    INSERT INTO runs (run_id, source_root, destination_root, conflict_policy, status,
                        created_utc, updated_utc, error_code, error_message, undo_of_run_id)
                    VALUES ($id, $source, $destination, $policy, $status, $created, $updated, NULL, NULL, $undo);
                    """, token,
                    ("$id", run.RunId.ToString("D")),
                    ("$source", run.SourceRoot),
                    ("$destination", run.DestinationRoot),
                    ("$policy", run.ConflictPolicy.ToString()),
                    ("$status", record.Status.ToString()),
                    ("$created", Format(record.CreatedUtc)),
                    ("$updated", Format(record.UpdatedUtc)),
                    ("$undo", run.UndoOfRunId?.ToString("D"))).ConfigureAwait(false);
                return record;
            },
            (connection, expected, token) => VerifyRunAsync(connection, expected, token),
            cancellationToken).ConfigureAwait(false);
    }

    public Task<JournalOperation> AppendPendingOperationAsync(NewJournalOperation operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var validation = JournalRules.Validate(operation);
        if (validation is not null) throw new ArgumentException(validation, nameof(operation));
        var now = clock.UtcNow.ToUniversalTime();
        return WriteAsync(
            async (connection, transaction, token) =>
            {
                var runStatus = (string?)await ScalarAsync(connection, transaction,
                    "SELECT status FROM runs WHERE run_id = $run;", token,
                    ("$run", operation.RunId.ToString("D"))).ConfigureAwait(false);
                if (runStatus is null) throw new InvalidOperationException("The run does not exist.");
                if (runStatus != nameof(JournalRunStatus.Running))
                    throw new InvalidOperationException("Operations can only be appended to a running run.");
                var sequence = (long)(await ScalarAsync(connection, transaction,
                    "SELECT COALESCE(MAX(sequence), 0) + 1 FROM operations WHERE run_id = $run;", token,
                    ("$run", operation.RunId.ToString("D"))).ConfigureAwait(false) ?? 0L);
                if (sequence is < 1 or > int.MaxValue)
                    throw new JournalUnavailableException("The operation sequence is exhausted.");
                await ExecuteAsync(connection, transaction, """
                    INSERT INTO operations (operation_id, run_id, sequence, original_path, destination_path,
                        source_volume_id, source_file_id, source_length, source_last_write_utc, sha256,
                        matched_rule, status, created_utc, updated_utc, error_code, error_message)
                    VALUES ($id, $run, $sequence, $original, $destination, $volume, $file, $length, $modified,
                        NULL, $rule, $status, $created, $updated, NULL, NULL);
                    """, token,
                    ("$id", operation.OperationId.ToString("D")),
                    ("$run", operation.RunId.ToString("D")),
                    ("$sequence", sequence),
                    ("$original", operation.OriginalPath),
                    ("$destination", operation.DestinationPath),
                    ("$volume", operation.SourceVolumeId),
                    ("$file", operation.SourceFileId),
                    ("$length", operation.SourceLength),
                    ("$modified", Format(operation.SourceLastWriteUtc)),
                    ("$rule", operation.MatchedRule),
                    ("$status", nameof(JournalOperationStatus.Pending)),
                    ("$created", Format(now)),
                    ("$updated", Format(now))).ConfigureAwait(false);
                return new JournalOperation(operation.OperationId, operation.RunId, (int)sequence,
                    operation.OriginalPath, operation.DestinationPath, operation.SourceVolumeId,
                    operation.SourceFileId, operation.SourceLength, operation.SourceLastWriteUtc, null,
                    operation.MatchedRule, JournalOperationStatus.Pending, now, now, null, null);
            },
            (connection, expected, token) => VerifyOperationAsync(connection, expected, token),
            cancellationToken);
    }

    public Task<JournalOperation> MarkOperationAsync(Guid operationId, JournalOperationStatus status,
        string? sha256, int? errorCode, string? errorMessage, CancellationToken cancellationToken)
    {
        if (operationId == Guid.Empty) throw new ArgumentException("An operation identifier is required.", nameof(operationId));
        if (!Enum.IsDefined(status)) throw new ArgumentOutOfRangeException(nameof(status));
        if (status == JournalOperationStatus.Pending)
            throw new ArgumentException("A pending operation cannot be marked pending.", nameof(status));
        if (errorMessage is { Length: > JournalRules.MaxErrorMessageLength })
            throw new ArgumentException("The error message is too long.", nameof(errorMessage));
        if (sha256 is not null && !JournalRules.IsSha256(sha256))
            throw new ArgumentException("A SHA-256 hash must be 64 hexadecimal characters.", nameof(sha256));
        if (status == JournalOperationStatus.Completed && string.IsNullOrWhiteSpace(sha256))
            throw new ArgumentException("A completed operation requires a SHA-256 hash.", nameof(sha256));
        var now = clock.UtcNow.ToUniversalTime();
        return WriteAsync(
            async (connection, transaction, token) =>
            {
                var current = await ReadOperationAsync(connection, transaction, operationId, token)
                    .ConfigureAwait(false) ?? throw new InvalidOperationException("The operation does not exist.");
                if (!JournalRules.CanTransition(current.Status, status))
                    throw new InvalidOperationException(
                        $"The operation cannot move from {current.Status} to {status}.");
                var normalizedHash = (sha256 ?? current.Sha256)?.ToLowerInvariant();
                await ExecuteAsync(connection, transaction, """
                    UPDATE operations
                    SET status = $status, sha256 = $sha256, error_code = $code,
                        error_message = $message, updated_utc = $updated
                    WHERE operation_id = $id;
                    """, token,
                    ("$status", status.ToString()),
                    ("$sha256", normalizedHash),
                    ("$code", errorCode),
                    ("$message", errorMessage),
                    ("$updated", Format(now)),
                    ("$id", operationId.ToString("D"))).ConfigureAwait(false);
                return current with
                {
                    Status = status,
                    Sha256 = normalizedHash,
                    ErrorCode = errorCode,
                    ErrorMessage = errorMessage,
                    UpdatedUtc = now
                };
            },
            (connection, expected, token) => VerifyOperationAsync(connection, expected, token),
            cancellationToken);
    }

    public Task<JournalRun> MarkRunAsync(Guid runId, JournalRunStatus status, int? errorCode,
        string? errorMessage, CancellationToken cancellationToken)
    {
        if (runId == Guid.Empty) throw new ArgumentException("A run identifier is required.", nameof(runId));
        if (!Enum.IsDefined(status)) throw new ArgumentOutOfRangeException(nameof(status));
        if (status == JournalRunStatus.Running)
            throw new ArgumentException("A run cannot be marked running.", nameof(status));
        if (errorMessage is { Length: > JournalRules.MaxErrorMessageLength })
            throw new ArgumentException("The error message is too long.", nameof(errorMessage));
        var now = clock.UtcNow.ToUniversalTime();
        return WriteAsync(
            async (connection, transaction, token) =>
            {
                var current = await ReadRunAsync(connection, transaction, runId, token)
                    .ConfigureAwait(false) ?? throw new InvalidOperationException("The run does not exist.");
                if (!JournalRules.CanTransition(current.Status, status))
                    throw new InvalidOperationException($"The run cannot move from {current.Status} to {status}.");
                if (!JournalRules.AllowsUnresolvedOperations(status))
                {
                    var unresolved = (long)(await ScalarAsync(connection, transaction,
                        "SELECT COUNT(*) FROM operations WHERE run_id = $run AND status IN ($pending, $ambiguous);",
                        token,
                        ("$run", runId.ToString("D")),
                        ("$pending", nameof(JournalOperationStatus.Pending)),
                        ("$ambiguous", nameof(JournalOperationStatus.Ambiguous))).ConfigureAwait(false) ?? 0L);
                    if (unresolved != 0)
                        throw new InvalidOperationException("The run still has unresolved operations.");
                }
                await ExecuteAsync(connection, transaction, """
                    UPDATE runs
                    SET status = $status, error_code = $code, error_message = $message, updated_utc = $updated
                    WHERE run_id = $id;
                    """, token,
                    ("$status", status.ToString()),
                    ("$code", errorCode),
                    ("$message", errorMessage),
                    ("$updated", Format(now)),
                    ("$id", runId.ToString("D"))).ConfigureAwait(false);
                return current with
                {
                    Status = status,
                    ErrorCode = errorCode,
                    ErrorMessage = errorMessage,
                    UpdatedUtc = now
                };
            },
            (connection, expected, token) => VerifyRunAsync(connection, expected, token),
            cancellationToken);
    }

    public Task<JournalRun?> GetRunAsync(Guid runId, CancellationToken cancellationToken)
    {
        if (runId == Guid.Empty) throw new ArgumentException("A run identifier is required.", nameof(runId));
        return ReadAsync((connection, token) => ReadRunAsync(connection, null, runId, token), cancellationToken);
    }

    public Task<IReadOnlyList<JournalRun>> GetUndoRunsAsync(Guid originalRunId,
        CancellationToken cancellationToken)
    {
        if (originalRunId == Guid.Empty)
            throw new ArgumentException("An original run identifier is required.", nameof(originalRunId));
        return ReadAsync<IReadOnlyList<JournalRun>>(async (connection, token) =>
        {
            var runs = new List<JournalRun>();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                SELECT {RunColumns} FROM runs WHERE undo_of_run_id = $id
                ORDER BY created_utc, rowid;
                """;
            command.Parameters.AddWithValue("$id", originalRunId.ToString("D"));
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) runs.Add(ReadRun(reader));
            return runs.AsReadOnly();
        }, cancellationToken);
    }

    public Task<IReadOnlyList<JournalOperation>> GetOperationsAsync(Guid runId,
        CancellationToken cancellationToken)
    {
        if (runId == Guid.Empty) throw new ArgumentException("A run identifier is required.", nameof(runId));
        return ReadAsync<IReadOnlyList<JournalOperation>>(async (connection, token) =>
        {
            var operations = new List<JournalOperation>();
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT {OperationColumns} FROM operations WHERE run_id = $run ORDER BY sequence;";
            command.Parameters.AddWithValue("$run", runId.ToString("D"));
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) operations.Add(ReadOperation(reader));
            return operations.AsReadOnly();
        }, cancellationToken);
    }

    public Task<IReadOnlyList<JournalRun>> GetUnfinishedRunsAsync(CancellationToken cancellationToken) =>
        ReadAsync<IReadOnlyList<JournalRun>>(async (connection, token) =>
        {
            var runs = new List<JournalRun>();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                SELECT {RunColumns}
                FROM runs WHERE status IN ($running, $recovery) ORDER BY created_utc, run_id;
                """;
            command.Parameters.AddWithValue("$running", nameof(JournalRunStatus.Running));
            command.Parameters.AddWithValue("$recovery", nameof(JournalRunStatus.RecoveryRequired));
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) runs.Add(ReadRun(reader));
            return runs.AsReadOnly();
        }, cancellationToken);

    public Task<IReadOnlyList<JournalOperation>> GetPendingOperationsAsync(CancellationToken cancellationToken) =>
        ReadAsync<IReadOnlyList<JournalOperation>>(async (connection, token) =>
        {
            var operations = new List<JournalOperation>();
            await using var command = connection.CreateCommand();
            command.CommandText =
                $"SELECT {OperationColumns} FROM operations WHERE status = $pending " +
                "ORDER BY created_utc, run_id, sequence;";
            command.Parameters.AddWithValue("$pending", nameof(JournalOperationStatus.Pending));
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) operations.Add(ReadOperation(reader));
            return operations.AsReadOnly();
        }, cancellationToken);

    public Task<IReadOnlyList<JournalRunSummary>> GetRecentRunsAsync(int limit,
        CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 1_000) throw new ArgumentOutOfRangeException(nameof(limit));
        return ReadAsync<IReadOnlyList<JournalRunSummary>>(async (connection, token) =>
        {
            var runs = new List<JournalRunSummary>();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT r.run_id, r.source_root, r.destination_root, r.conflict_policy, r.status,
                       r.created_utc, r.updated_utc, r.error_code, r.error_message, r.undo_of_run_id,
                       COUNT(o.operation_id),
                       COALESCE(SUM(CASE WHEN o.status = $completed THEN 1 ELSE 0 END), 0),
                       COALESCE(SUM(CASE WHEN o.status = $skipped THEN 1 ELSE 0 END), 0),
                       COALESCE(SUM(CASE WHEN o.status = $failed THEN 1 ELSE 0 END), 0),
                       COALESCE(SUM(CASE WHEN o.status = $pending THEN 1 ELSE 0 END), 0),
                       COALESCE(SUM(CASE WHEN o.status = $ambiguous THEN 1 ELSE 0 END), 0),
                       COALESCE(SUM(CASE WHEN o.status = $recovered THEN 1 ELSE 0 END), 0),
                       COALESCE(SUM(CASE WHEN o.status = $notExecuted THEN 1 ELSE 0 END), 0)
                FROM runs r LEFT JOIN operations o ON o.run_id = r.run_id
                GROUP BY r.run_id, r.source_root, r.destination_root, r.conflict_policy, r.status,
                         r.created_utc, r.updated_utc, r.error_code, r.error_message, r.undo_of_run_id
                ORDER BY r.created_utc DESC, r.run_id DESC
                LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$completed", nameof(JournalOperationStatus.Completed));
            command.Parameters.AddWithValue("$skipped", nameof(JournalOperationStatus.Skipped));
            command.Parameters.AddWithValue("$failed", nameof(JournalOperationStatus.Failed));
            command.Parameters.AddWithValue("$pending", nameof(JournalOperationStatus.Pending));
            command.Parameters.AddWithValue("$ambiguous", nameof(JournalOperationStatus.Ambiguous));
            command.Parameters.AddWithValue("$recovered", nameof(JournalOperationStatus.RecoveredCompleted));
            command.Parameters.AddWithValue("$notExecuted", nameof(JournalOperationStatus.NotExecuted));
            command.Parameters.AddWithValue("$limit", limit);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                runs.Add(new(ReadRun(reader),
                    ReadCount(reader, 10),
                    ReadCount(reader, 11),
                    ReadCount(reader, 12),
                    ReadCount(reader, 13),
                    ReadCount(reader, 14),
                    ReadCount(reader, 15),
                    ReadCount(reader, 16),
                    ReadCount(reader, 17)));
            }
            return runs.AsReadOnly();
        }, cancellationToken);
    }

    public void Dispose() => gate.Dispose();

    private async Task InitializeCoreAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (initialized) return;
            var directory = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrWhiteSpace(directory))
                throw new JournalUnavailableException("The journal path has no parent directory.");
            Directory.CreateDirectory(directory);
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteScalarAsync(connection, null, "PRAGMA journal_mode=WAL;", cancellationToken)
                .ConfigureAwait(false);
            var version = Convert.ToInt64(
                await ScalarAsync(connection, null, "PRAGMA user_version;", cancellationToken).ConfigureAwait(false),
                CultureInfo.InvariantCulture);
            if (version == 0)
                await CreateSchemaAsync(connection, cancellationToken).ConfigureAwait(false);
            else if (version == 1)
                await MigrateVersion1Async(connection, cancellationToken).ConfigureAwait(false);
            else if (version == 2)
                await MigrateVersion2Async(connection, cancellationToken).ConfigureAwait(false);
            else if (version != SchemaVersion)
                throw new JournalUnavailableException(
                    $"The journal schema version {version} is not supported by this build.");
            else
                await VerifySchemaAsync(connection, cancellationToken).ConfigureAwait(false);
            initialized = true;
        }
        catch (JournalUnavailableException) { throw; }
        catch (Exception ex) when (IsUnavailable(ex))
        {
            throw new JournalUnavailableException(
                "The operation journal could not be created or opened.", ex);
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task CreateSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, """
            CREATE TABLE runs (
                run_id TEXT NOT NULL PRIMARY KEY,
                source_root TEXT NOT NULL,
                destination_root TEXT NOT NULL,
                conflict_policy TEXT NOT NULL,
                status TEXT NOT NULL,
                created_utc TEXT NOT NULL,
                updated_utc TEXT NOT NULL,
                error_code INTEGER NULL,
                error_message TEXT NULL,
                undo_of_run_id TEXT NULL
            );
            """, cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, """
            CREATE TABLE operations (
                operation_id TEXT NOT NULL PRIMARY KEY,
                run_id TEXT NOT NULL,
                sequence INTEGER NOT NULL,
                original_path TEXT NOT NULL,
                destination_path TEXT NOT NULL,
                source_volume_id TEXT NOT NULL,
                source_file_id TEXT NOT NULL,
                source_length INTEGER NOT NULL,
                source_last_write_utc TEXT NOT NULL,
                sha256 TEXT NULL,
                matched_rule TEXT NULL,
                status TEXT NOT NULL,
                created_utc TEXT NOT NULL,
                updated_utc TEXT NOT NULL,
                error_code INTEGER NULL,
                error_message TEXT NULL,
                FOREIGN KEY (run_id) REFERENCES runs(run_id) ON DELETE RESTRICT,
                UNIQUE (run_id, sequence)
            );
            """, cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction,
            "CREATE INDEX ix_operations_pending ON operations (created_utc) WHERE status = 'Pending';",
            cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction,
            "CREATE INDEX ix_operations_run_sequence ON operations (run_id, sequence);",
            cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction,
            "CREATE INDEX ix_runs_undo_of ON runs (undo_of_run_id) WHERE undo_of_run_id IS NOT NULL;",
            cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, $"PRAGMA user_version = {SchemaVersion};",
            cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Additive migration from the original journal. Existing runs keep a null undo link. The undo
    /// index is intentionally non-unique so a partial undo can be repeated for the remaining files.
    /// </summary>
    private static async Task MigrateVersion1Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction,
            "ALTER TABLE runs ADD COLUMN undo_of_run_id TEXT NULL;", cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction,
            "CREATE INDEX ix_runs_undo_of ON runs (undo_of_run_id) WHERE undo_of_run_id IS NOT NULL;",
            cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, $"PRAGMA user_version = {SchemaVersion};",
            cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        await VerifySchemaAsync(connection, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Version 2 enforced one undo per original run. Partial undo may now be repeated, so the unique
    /// index is replaced by a non-unique lookup index. Existing rows are not changed.
    /// </summary>
    private static async Task MigrateVersion2Async(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, "DROP INDEX IF EXISTS ix_runs_undo_of;",
            cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction,
            "CREATE INDEX ix_runs_undo_of ON runs (undo_of_run_id) WHERE undo_of_run_id IS NOT NULL;",
            cancellationToken).ConfigureAwait(false);
        await ExecuteAsync(connection, transaction, $"PRAGMA user_version = {SchemaVersion};",
            cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        await VerifySchemaAsync(connection, cancellationToken).ConfigureAwait(false);
    }

    private static async Task VerifySchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        var count = Convert.ToInt64(await ScalarAsync(connection, null, """
            SELECT COUNT(*) FROM sqlite_master
            WHERE type = 'table' AND name IN ('runs', 'operations');
            """, cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        if (count != 2)
            throw new JournalUnavailableException("The journal schema is incomplete.");
    }

    private async Task<T> WriteAsync<T>(
        Func<SqliteConnection, SqliteTransaction, CancellationToken, Task<T>> write,
        Func<SqliteConnection, T, CancellationToken, Task> verify,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureInitialized();
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = (SqliteTransaction)await connection
                .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var result = await write(connection, transaction, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            await verify(connection, result, cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (JournalUnavailableException) { throw; }
        catch (Exception ex) when (IsUnavailable(ex))
        {
            throw new JournalUnavailableException(
                "The operation journal is unavailable or a write could not be verified.", ex);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<T> ReadAsync<T>(
        Func<SqliteConnection, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureInitialized();
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            return await read(connection, cancellationToken).ConfigureAwait(false);
        }
        catch (JournalUnavailableException) { throw; }
        catch (Exception ex) when (IsUnavailable(ex))
        {
            throw new JournalUnavailableException("The operation journal could not be read.", ex);
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task VerifyRunAsync(SqliteConnection connection, JournalRun expected,
        CancellationToken cancellationToken)
    {
        var actual = await ReadRunAsync(connection, null, expected.RunId, cancellationToken).ConfigureAwait(false);
        if (actual is null || actual.Status != expected.Status || actual.SourceRoot != expected.SourceRoot ||
            actual.DestinationRoot != expected.DestinationRoot ||
            actual.ConflictPolicy != expected.ConflictPolicy || actual.CreatedUtc != expected.CreatedUtc ||
            actual.UpdatedUtc != expected.UpdatedUtc || actual.ErrorCode != expected.ErrorCode ||
            actual.ErrorMessage != expected.ErrorMessage || actual.UndoOfRunId != expected.UndoOfRunId)
            throw new JournalUnavailableException("The journal run write could not be verified.");
    }

    private static async Task VerifyOperationAsync(SqliteConnection connection, JournalOperation expected,
        CancellationToken cancellationToken)
    {
        var actual = await ReadOperationAsync(connection, null, expected.OperationId, cancellationToken)
            .ConfigureAwait(false);
        if (actual is null || actual.RunId != expected.RunId || actual.Sequence != expected.Sequence ||
            actual.OriginalPath != expected.OriginalPath || actual.DestinationPath != expected.DestinationPath ||
            actual.SourceVolumeId != expected.SourceVolumeId || actual.SourceFileId != expected.SourceFileId ||
            actual.SourceLength != expected.SourceLength ||
            actual.SourceLastWriteUtc != expected.SourceLastWriteUtc || actual.Sha256 != expected.Sha256 ||
            actual.MatchedRule != expected.MatchedRule || actual.Status != expected.Status ||
            actual.CreatedUtc != expected.CreatedUtc || actual.UpdatedUtc != expected.UpdatedUtc ||
            actual.ErrorCode != expected.ErrorCode || actual.ErrorMessage != expected.ErrorMessage)
            throw new JournalUnavailableException("The journal operation write could not be verified.");
    }

    private static async Task<JournalRun?> ReadRunAsync(SqliteConnection connection,
        SqliteTransaction? transaction, Guid runId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT {RunColumns}
            FROM runs WHERE run_id = $id;
            """;
        command.Parameters.AddWithValue("$id", runId.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadRun(reader) : null;
    }

    private static JournalRun ReadRun(SqliteDataReader reader) => new(
        Guid.Parse(reader.GetString(0)),
        reader.GetString(1),
        reader.GetString(2),
        Enum.Parse<ConflictPolicy>(reader.GetString(3)),
        Enum.Parse<JournalRunStatus>(reader.GetString(4)),
        ReadTimestamp(reader, 5),
        ReadTimestamp(reader, 6),
        reader.IsDBNull(7) ? null : reader.GetInt32(7),
        reader.IsDBNull(8) ? null : reader.GetString(8),
        reader.IsDBNull(9) ? null : Guid.Parse(reader.GetString(9)));

    private static async Task<JournalOperation?> ReadOperationAsync(SqliteConnection connection,
        SqliteTransaction? transaction, Guid operationId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {OperationColumns} FROM operations WHERE operation_id = $id;";
        command.Parameters.AddWithValue("$id", operationId.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadOperation(reader) : null;
    }

    private static JournalOperation ReadOperation(SqliteDataReader reader) => new(
        Guid.Parse(reader.GetString(0)),
        Guid.Parse(reader.GetString(1)),
        checked((int)reader.GetInt64(2)),
        reader.GetString(3),
        reader.GetString(4),
        reader.GetString(5),
        reader.GetString(6),
        reader.GetInt64(7),
        ReadTimestamp(reader, 8),
        reader.IsDBNull(9) ? null : reader.GetString(9),
        reader.IsDBNull(10) ? null : reader.GetString(10),
        Enum.Parse<JournalOperationStatus>(reader.GetString(11)),
        ReadTimestamp(reader, 12),
        ReadTimestamp(reader, 13),
        reader.IsDBNull(14) ? null : reader.GetInt32(14),
        reader.IsDBNull(15) ? null : reader.GetString(15));

    private static int ReadCount(SqliteDataReader reader, int ordinal) =>
        checked((int)reader.GetInt64(ordinal));

    private static DateTimeOffset ReadTimestamp(SqliteDataReader reader, int ordinal) =>
        DateTimeOffset.Parse(reader.GetString(ordinal), CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind);

    private static string Format(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, null, "PRAGMA foreign_keys=ON;", cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, null, $"PRAGMA busy_timeout={BusyTimeoutMilliseconds};",
                cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, null, "PRAGMA synchronous=FULL;", cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string sql, CancellationToken cancellationToken, params (string Name, object? Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<object?> ExecuteScalarAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, SqliteTransaction? transaction,
        string sql, CancellationToken cancellationToken, params (string Name, object? Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    private void EnsureInitialized()
    {
        if (!initialized) throw new InvalidOperationException("The operation journal has not been initialized.");
    }

    private static bool IsUnavailable(Exception exception) => exception is SqliteException or IOException or
        UnauthorizedAccessException or NotSupportedException or SecurityException;

    private static string ValidatePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("The journal path must be absolute.", nameof(path));
        return Path.GetFullPath(path);
    }
}
