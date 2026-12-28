using System.Text;
using FileOrganizer.Analysis.Windows;
using FileOrganizer.Engine;
using FileOrganizer.Platform;
using FileOrganizer.Storage;

Console.OutputEncoding = Encoding.UTF8;

const string usage = """
    preview  <folder> [--mode conservative|balanced|aggressive] [--csv <new file>]   Show the plan. Nothing moves.
    organize <folder> [--mode conservative|balanced|aggressive]                      Move the files into folders.
                      [--inside <subfolder>]  For both: also sort the files inside this folder. Can be repeated.
    undo     [run number]                                                            Put them back. Uses the latest run by default.
    history                                                                          List past runs.
    """;

try
{
    return args.FirstOrDefault() switch
    {
        "preview" => Preview(args[1..]),
        "organize" => Organize(args[1..]),
        "undo" => Undo(args[1..]),
        "history" => ShowHistory(),
        _ => Fail(usage),
    };
}
catch (UserError e)
{
    return Fail(e.Message);
}

static int Preview(string[] args)
{
    var (folder, mode, csv, inside) = Read(args, allowCsv: true);
    var plan = Plan.Create(folder, mode, AppData.KnownCourses(), WindowsPictureReader.TryCreate(), ignored: AppData.IgnoredFolders(), inside: inside, placed: AppData.Placed());
    PlanPrinter.Print(plan);
    Console.WriteLine("Nothing was moved.");
    if (csv is not null) PlanPrinter.SaveCsv(plan, csv);
    return 0;
}

static int Organize(string[] args)
{
    var (folder, mode, _, inside) = Read(args, allowCsv: false);
    AppData.CheckSafeToOrganize(folder);
    if (AppData.IsSyncedByOneDrive(folder))
        Console.WriteLine("Note: OneDrive syncs this folder, so moves will also show up on your other devices.");
    using var history = Open(out var organizer);

    // Ctrl+C finishes the current file, then stops. What was already moved can still be undone.
    using var stop = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

    var plan = Plan.Create(folder, mode, history.Courses(), WindowsPictureReader.TryCreate(), ignored: history.IgnoredFolders(), inside: inside, placed: history.Placed());
    PlanPrinter.Print(plan);
    var report = plan.Apply(history, organizer, stop.Token);
    Console.WriteLine($"Moved {report.Changed} files.{(stop.IsCancellationRequested ? " Stopped early, with {report.Stopped} not moved yet." : "")}");
    PrintProblems("Not moved", report.Problems);
    if (report.Removed.Count > 0) Console.WriteLine($"Removed {report.Removed.Count} folders that are empty now. Undo brings them back.");
    if (report.Changed > 0)
        Console.WriteLine($"This is run {report.RunId}. To put everything back, paste this into PowerShell:\n\n  & \"{Path.Combine(AppContext.BaseDirectory, "FileOrganizer.Cli.exe")}\" undo {report.RunId}\n");
    return 0;
}

static int Undo(string[] args)
{
    using var history = Open(out var organizer);
    var runs = history.Runs();
    long number = 0;
    if (args.Length > 1 || (args.Length == 1 && !long.TryParse(args[0], out number))) return Fail(usage);
    var run = args.Length == 1
        ? runs.FirstOrDefault(r => r.Id == number)
        : runs.LastOrDefault(r => r.Moved > r.Undone);
    if (run is null) return Fail(args.Length == 1 ? $"There is no run {number}." : "There is nothing to undo.");

    var report = organizer.Undo(run.Id);
    Console.WriteLine($"Put back {report.Changed} files in {run.Root} (run {run.Id}).");
    PrintProblems("Left where they are", report.Problems);
    return 0;
}

static int ShowHistory()
{
    using var history = Open(out _);
    foreach (var r in history.Runs())
        Console.WriteLine($"{r.Id,4}  {r.Started.ToLocalTime():yyyy-MM-dd HH:mm}  moved {r.Moved}, put back {r.Undone}  {r.Mode}  {r.Root}");
    return 0;
}

static History Open(out Organizer organizer)
{
    var history = AppData.OpenHistory(out organizer, out var recovered);
    if (recovered > 0) Console.WriteLine($"The last run was interrupted. Checked {recovered} unfinished steps against the real files.");
    return history;
}

static (string Folder, Mode Mode, string? Csv, IReadOnlyList<string> Inside) Read(string[] args, bool allowCsv)
{
    string? folder = null, csv = null;
    var mode = Mode.Balanced;
    var inside = new List<string>();
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--mode" && i + 1 < args.Length)
        {
            mode = args[++i].ToLowerInvariant() switch
            {
                "conservative" => Mode.Conservative, "balanced" => Mode.Balanced, "aggressive" => Mode.Aggressive,
                _ => throw new UserError("The mode must be conservative, balanced, or aggressive."),
            };
        }
        else if (allowCsv && args[i] == "--csv" && i + 1 < args.Length) csv = Path.GetFullPath(args[++i]);
        else if (args[i] == "--inside" && i + 1 < args.Length) inside.Add(args[++i]);
        else if (folder is null && !args[i].StartsWith("--")) folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[i]));
        else throw new UserError($"Didn't understand \"{args[i]}\".");
    }
    if (folder is null) throw new UserError("Say which folder to use.");
    if (!Directory.Exists(folder)) throw new UserError($"Folder not found: {folder}");
    if (csv is not null && File.Exists(csv)) throw new UserError($"That report already exists, so it was left alone: {csv}");
    if (csv is not null && string.Equals(Path.GetDirectoryName(csv), folder, StringComparison.OrdinalIgnoreCase))
        throw new UserError("Save the report outside the folder being checked.");
    inside = inside.Select(f => Path.GetFullPath(f, folder)).ToList();
    if (inside.FirstOrDefault(f => !Directory.Exists(f)) is { } missing) throw new UserError($"Folder not found: {missing}");
    return (folder, mode, csv, inside);
}

static void PrintProblems(string title, IReadOnlyList<Problem> problems)
{
    if (problems.Count == 0) return;
    Console.WriteLine($"{title} ({problems.Count})");
    foreach (var p in problems) Console.WriteLine($"  {Path.GetFileName(p.Path)}  <- {p.Reason}");
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
