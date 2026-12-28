using Microsoft.Data.Sqlite;

namespace FileOrganizer.Storage;

public enum OperationKind { CreateFolder, Move, RemoveFolder }

/// <summary>
/// Planned: written down but not confirmed. Done: happened. Undoing: a reversal was started.
/// Undone: reversed. Skipped: never happened.
/// </summary>
public enum OperationStatus { Planned, Done, Undoing, Undone, Skipped }

/// <summary>
/// One change. For moves, FileId, Size, and Modified identify the exact file that was moved. For a removed folder, From
/// is that folder, and Modified is when it was created.
/// </summary>
public sealed record Operation(
    long Id, long RunId, OperationKind Kind, string From, string To,
    string FileId, long Size, long Modified, OperationStatus Status, string? Note);

/// <summary>A folder in a run that the app wasn't sure about, so the user should check it.</summary>
/// <param name="Folder">Its path below the organized folder.</param>
/// <param name="IsSource">True if files were taken out of it, false if files were put in it.</param>
/// <param name="Reason">Why, as the end of a sentence such as "it has a program that might use the other files".</param>
public sealed record Doubt(string Folder, bool IsSource, string Reason)
{
    /// <summary>True if this file was taken out of that folder itself, or put anywhere in it.</summary>
    /// <param name="from">The folder the file was in, below the organized folder.</param>
    /// <param name="to">The folder it was moved to.</param>
    public bool IsAbout(string from, string to) => IsSource ? from.Equals(Folder, StringComparison.OrdinalIgnoreCase)
        : (to + Path.DirectorySeparatorChar).StartsWith(Folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}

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
                CREATE TABLE IF NOT EXISTS doubts (run_id INTEGER NOT NULL, folder TEXT NOT NULL, is_source INTEGER NOT NULL, reason TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS ignored (folder TEXT PRIMARY KEY);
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
    public long StartRun(string root, string mode, IEnumerable<Operation> operations, IEnumerable<Doubt>? doubts = null)
    {
        using var transaction = _db.BeginTransaction();
        var run = (long)Scalar("INSERT INTO runs (root, mode, started) VALUES ($a, $b, $c) RETURNING id",
            transaction, root, mode, DateTime.UtcNow.ToString("O"))!;
        foreach (var o in operations)
            Scalar("""
                INSERT INTO operations (run_id, kind, source, target, file_id, size, modified, status)
                VALUES ($a, $b, $c, $d, $e, $f, $g, 'Planned')
                """, transaction, run, o.Kind.ToString(), o.From, o.To, o.FileId, o.Size, o.Modified);
        foreach (var d in doubts ?? [])
            Scalar("INSERT INTO doubts (run_id, folder, is_source, reason) VALUES ($a, $b, $c, $d)", transaction, run, d.Folder, d.IsSource ? 1 : 0, d.Reason);
        transaction.Commit();
        return run;
    }

    /// <summary>Adds one more planned change to a run that has started, and returns it with its number.</summary>
    public Operation Add(Operation o) => o with
    {
        Status = OperationStatus.Planned,
        Id = (long)Scalar("""
            INSERT INTO operations (run_id, kind, source, target, file_id, size, modified, status)
            VALUES ($a, $b, $c, $d, $e, $f, $g, 'Planned') RETURNING id
            """, null, o.RunId, o.Kind.ToString(), o.From, o.To, o.FileId, o.Size, o.Modified)!,
    };

    public void SetStatus(Operation operation, OperationStatus status, string? note = null) =>
        Scalar("UPDATE operations SET status = $a, note = $b WHERE id = $c", null, status.ToString(), (object?)note ?? DBNull.Value, operation.Id);

    public IReadOnlyList<Operation> Operations(long run) => ReadOperations("run_id = $a", run);

    /// <summary>Folders in a run that the user should check. Runs from before the app saved these have none.</summary>
    public IReadOnlyList<Doubt> Doubts(long run)
    {
        using var command = Command("SELECT folder, is_source, reason FROM doubts WHERE run_id = $a ORDER BY rowid", null, run);
        using var reader = command.ExecuteReader();
        var doubts = new List<Doubt>();
        while (reader.Read()) doubts.Add(new(reader.GetString(0), reader.GetInt64(1) == 1, reader.GetString(2)));
        return doubts;
    }

    /// <summary>Runs with folders to check, unless all files that the doubt is about were put back.</summary>
    public IReadOnlySet<long> RunsToCheck()
    {
        var runs = new List<(long Id, string Root)>();
        using (var command = Command("SELECT id, root FROM runs WHERE id IN (SELECT run_id FROM doubts)", null))
        using (var reader = command.ExecuteReader())
            while (reader.Read()) runs.Add((reader.GetInt64(0), reader.GetString(1)));
        return runs.Where(r =>
        {
            var doubts = Doubts(r.Id);
            string Below(string file) => Path.GetRelativePath(r.Root, Path.GetDirectoryName(file)!);
            return Operations(r.Id).Any(o => o is { Kind: OperationKind.Move, Status: OperationStatus.Done } && doubts.Any(d => d.IsAbout(Below(o.From), Below(o.To))));
        }).Select(r => r.Id).ToHashSet();
    }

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

    /// <summary>Folders the user chose to leave alone, as full paths.</summary>
    public IReadOnlyList<string> IgnoredFolders()
    {
        using var command = Command("SELECT folder FROM ignored ORDER BY folder", null);
        using var reader = command.ExecuteReader();
        var folders = new List<string>();
        while (reader.Read()) folders.Add(reader.GetString(0));
        return folders;
    }

    /// <summary>Where the app has put files, as real full paths, without ones that were put back.</summary>
    public IReadOnlyList<string> Placed()
    {
        using var command = Command("SELECT r.root, o.target FROM operations o JOIN runs r ON r.id = o.run_id WHERE o.kind = 'Move' AND o.status = 'Done'", null);
        using var reader = command.ExecuteReader();
        var files = new List<string>();
        var real = new Dictionary<string, string>();
        while (reader.Read())
        {
            var (root, target) = (reader.GetString(0), reader.GetString(1));
            if (!real.TryGetValue(root, out var at)) real[root] = at = RealPath.Of(root);
            files.Add(Path.Combine(at, Path.GetRelativePath(root, target)));
        }
        return files;
    }

    public void SetIgnored(string folder, bool ignored)
    {
        var typed = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        folder = RealPath.Of(folder);
        // Compared here, because the database only ignores case for English letters.
        var same = IgnoredFolders().Where(f => f.Equals(folder, StringComparison.OrdinalIgnoreCase) || f.Equals(typed, StringComparison.OrdinalIgnoreCase)).ToList();
        using var transaction = _db.BeginTransaction();
        foreach (var old in same) Scalar("DELETE FROM ignored WHERE folder = $a", transaction, old);
        if (ignored) Scalar("INSERT INTO ignored (folder) VALUES ($a)", transaction, folder);
        transaction.Commit();
    }

    /// <summary>
    /// Forgets every run, so none of them can be undone any more. Files are not touched. Courses and ignored folders
    /// are kept, so later runs still use the same folders. Run numbers are not reused, so an old undo command can't hit a new run.
    /// </summary>
    public void Clear()
    {
        using (var transaction = _db.BeginTransaction())
        {
            Scalar("DELETE FROM doubts", transaction);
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
