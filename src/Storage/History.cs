using Microsoft.Data.Sqlite;

namespace FileOrganizer.Storage;

public enum OperationKind { CreateFolder, Move }

/// <summary>
/// Planned: written down but not confirmed. Done: happened. Undoing: a reversal was started.
/// Undone: reversed. Skipped: never happened.
/// </summary>
public enum OperationStatus { Planned, Done, Undoing, Undone, Skipped }

/// <summary>One change. For moves, FileId, Size, and Modified identify the exact file that was moved.</summary>
public sealed record Operation(
    long Id, long RunId, OperationKind Kind, string From, string To,
    string FileId, long Size, long Modified, OperationStatus Status, string? Note);

public sealed record Run(long Id, string Root, string Mode, DateTime Started, int Moved, int Undone);

/// <summary>
/// The saved record of every change. Changes are written here before they are made, and it survives restarts.
/// Only one copy of the app can have it open at a time.
/// </summary>
public sealed class History : IDisposable
{
    private readonly FileStream _lock;
    private readonly SqliteConnection _db;

    public History(string dataFolder)
    {
        Directory.CreateDirectory(dataFolder);
        _lock = new FileStream(Path.Combine(dataFolder, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            _db = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(dataFolder, "history.db"),
                Pooling = false,
            }.ToString());
            _db.Open();
            // FULL makes SQLite wait until each record is safely on disk before a file is touched.
            Execute("""
                PRAGMA synchronous = FULL;
                PRAGMA foreign_keys = ON;
                CREATE TABLE IF NOT EXISTS runs (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, root TEXT NOT NULL, mode TEXT NOT NULL, started TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS operations (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, run_id INTEGER NOT NULL REFERENCES runs(id), kind TEXT NOT NULL,
                    source TEXT NOT NULL, target TEXT NOT NULL, file_id TEXT NOT NULL, size INTEGER NOT NULL,
                    modified INTEGER NOT NULL, status TEXT NOT NULL, note TEXT);
                CREATE TABLE IF NOT EXISTS courses (code TEXT PRIMARY KEY, label TEXT);
                CREATE INDEX IF NOT EXISTS operations_run ON operations(run_id);
                """);
        }
        catch
        {
            _db?.Dispose();
            _lock.Dispose();
            throw;
        }
    }

    /// <summary>Saves a whole run as planned, before any of it happens.</summary>
    public long StartRun(string root, string mode, IEnumerable<Operation> operations)
    {
        using var transaction = _db.BeginTransaction();
        var run = (long)Scalar("INSERT INTO runs (root, mode, started) VALUES ($a, $b, $c) RETURNING id",
            transaction, root, mode, DateTime.UtcNow.ToString("O"))!;
        foreach (var o in operations)
            Scalar("""
                INSERT INTO operations (run_id, kind, source, target, file_id, size, modified, status)
                VALUES ($a, $b, $c, $d, $e, $f, $g, 'Planned')
                """, transaction, run, o.Kind.ToString(), o.From, o.To, o.FileId, o.Size, o.Modified);
        transaction.Commit();
        return run;
    }

    public void SetStatus(Operation operation, OperationStatus status, string? note = null) =>
        Scalar("UPDATE operations SET status = $a, note = $b WHERE id = $c", null, status.ToString(), (object?)note ?? DBNull.Value, operation.Id);

    public IReadOnlyList<Operation> Operations(long run) => ReadOperations("run_id = $a", run);

    /// <summary>Changes that were started but never confirmed, for example because of a crash.</summary>
    public IReadOnlyList<Operation> Unfinished() => ReadOperations("status IN ('Planned', 'Undoing') AND $a = 0", 0);

    public IReadOnlyList<Run> Runs()
    {
        using var command = Command("""
            SELECT r.id, r.root, r.mode, r.started,
                   COUNT(CASE WHEN o.kind = 'Move' AND o.status IN ('Done', 'Undone') THEN 1 END),
                   COUNT(CASE WHEN o.kind = 'Move' AND o.status = 'Undone' THEN 1 END)
            FROM runs r LEFT JOIN operations o ON o.run_id = r.id GROUP BY r.id ORDER BY r.id
            """, null);
        using var reader = command.ExecuteReader();
        var runs = new List<Run>();
        while (reader.Read())
            runs.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                DateTime.Parse(reader.GetString(3), null, System.Globalization.DateTimeStyles.RoundtripKind),
                reader.GetInt32(4), reader.GetInt32(5)));
        return runs;
    }

    /// <summary>Courses found in earlier runs, as a code and an optional short name.</summary>
    public IReadOnlyList<(string Code, string? Label)> Courses()
    {
        using var command = Command("SELECT code, label FROM courses ORDER BY code", null);
        using var reader = command.ExecuteReader();
        var courses = new List<(string, string?)>();
        while (reader.Read()) courses.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
        return courses;
    }

    public void RememberCourses(IEnumerable<(string Code, string? Label)> courses)
    {
        using var transaction = _db.BeginTransaction();
        foreach (var (code, label) in courses)
            Scalar("INSERT INTO courses (code, label) VALUES ($a, $b) ON CONFLICT DO NOTHING", transaction, code, (object?)label ?? DBNull.Value);
        transaction.Commit();
    }

    /// <summary>
    /// Forgets every run, so none of them can be undone any more. Files are not touched. Courses are kept, so later
    /// runs still use the same folders. Run numbers are not reused, so an old undo command can't hit a new run.
    /// </summary>
    public void Clear()
    {
        using (var transaction = _db.BeginTransaction())
        {
            Scalar("DELETE FROM operations", transaction);
            Scalar("DELETE FROM runs", transaction);
            transaction.Commit();
        }
        Execute("VACUUM"); // deleted rows, including file names, otherwise stay readable in the database file
    }

    public void Dispose()
    {
        _db.Dispose();
        _lock.Dispose();
    }

    private List<Operation> ReadOperations(string where, object value)
    {
        using var command = Command($"""
            SELECT id, run_id, kind, source, target, file_id, size, modified, status, note
            FROM operations WHERE {where} ORDER BY id
            """, null, value);
        using var reader = command.ExecuteReader();
        var result = new List<Operation>();
        while (reader.Read())
            result.Add(new(reader.GetInt64(0), reader.GetInt64(1), Enum.Parse<OperationKind>(reader.GetString(2)),
                reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetInt64(6), reader.GetInt64(7),
                Enum.Parse<OperationStatus>(reader.GetString(8)), reader.IsDBNull(9) ? null : reader.GetString(9)));
        return result;
    }

    private void Execute(string sql)
    {
        using var command = Command(sql, null);
        command.ExecuteNonQuery();
    }

    private object? Scalar(string sql, SqliteTransaction? transaction, params object[] values)
    {
        using var command = Command(sql, transaction, values);
        return command.ExecuteScalar();
    }

    // Values are always passed as parameters named $a, $b, $c and so on.
    private SqliteCommand Command(string sql, SqliteTransaction? transaction, params object[] values)
    {
        var command = _db.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        for (var i = 0; i < values.Length; i++) command.Parameters.AddWithValue("$" + (char)('a' + i), values[i]);
        return command;
    }
}
