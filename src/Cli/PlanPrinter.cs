using System.Text;
using FileOrganizer.Core;
using FileOrganizer.Engine;

internal static class PlanPrinter
{
    public static void Print(Plan plan)
    {
        var inside = plan.Items.Count(i => i.From.Count > 0);
        Console.WriteLine($"{plan.Items.Count - inside} loose files{(inside > 0 ? $" and {inside} inside folders" : "")} in {plan.Folder}, {plan.Mode.ToString().ToLowerInvariant()} ({Plan.Threshold(plan.Mode)}). Read in {plan.Time.TotalSeconds:0.0}s.");
        if (plan.Courses.Count > 0)
            Console.WriteLine("Courses found: " + string.Join(", ", plan.Courses.Select(c => c.Label is null ? c.Code : $"{c.Label} ({c.Code})")));

        foreach (var group in plan.Items.Where(i => i.Outcome == Outcome.Sorted)
                     .GroupBy(i => string.Join(" / ", i.Target)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"\n{group.Key} ({group.Count()})");
            foreach (var i in group) Console.WriteLine($"  {i.Score,3}  {Name(i)}  <- {Why(i)}");
        }

        foreach (var (folder, reason) in plan.UnsureFolders) Console.WriteLine($"\nPlease check \"{folder}\", because {reason}.");
        foreach (var (folder, reason) in plan.UnsureSources) Console.WriteLine($"\nPlease check \"{folder}\", because files would leave it and {reason}.");
        if (plan.LeftFolders.Count > 0) Console.WriteLine($"\nFolders left alone ({plan.LeftFolders.Count})");
        foreach (var (folder, reason) in plan.LeftFolders) Console.WriteLine($"  {folder}  <- {reason}");

        if (plan.EmptiedFolders.Count > 0) Console.WriteLine($"\nFolders that would be empty, so they would be removed ({plan.EmptiedFolders.Count})");
        foreach (var folder in plan.EmptiedFolders) Console.WriteLine($"  {folder}");

        var left = plan.Items.Where(i => i.Outcome != Outcome.Sorted).ToList();
        Console.WriteLine($"\nLeft where they are ({left.Count})");
        foreach (var i in left)
            Console.WriteLine($"  {i.Score,3}  {Name(i)}  <- {Status(i)}"
                + (i.Suggestion.Path.Count > 0 ? $"; best match {string.Join(" / ", i.Suggestion.Path)}: {Why(i)}" : ""));
        Console.WriteLine($"\nPlan: sort {plan.Items.Count - left.Count}, leave {left.Count}, skip {plan.Skipped}.");
    }

    public static void SaveCsv(Plan plan, string path)
    {
        using var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew), new UTF8Encoding(true));
        writer.WriteLine("File,Suggested folder,Score,Result,Why,Next best,Wrong? Put the right folder here");
        foreach (var i in plan.Items)
            writer.WriteLine(string.Join(',', new[]
            {
                Name(i), string.Join(" / ", i.Outcome == Outcome.Sorted ? i.Target : i.Suggestion.Path), i.Score.ToString(),
                i.Outcome == Outcome.Sorted ? "Would move" : Status(i), Why(i), i.Suggestion.NextBest ?? "", "",
            }.Select(v => $"\"{v.Replace("\"", "\"\"")}\"")));
        Console.WriteLine($"Report saved to {path}");
    }

    private static string Why(PlanItem i) => string.Join(", ", i.Suggestion.Reasons);

    private static string Name(PlanItem i) => Path.Combine([.. i.From, i.Name]);

    private static string Status(PlanItem i) => i.StaysBecause ?? i.Outcome switch
    {
        Outcome.Settled => "already in the right place",
        Outcome.Ignored => $"fits \"{i.IgnoredFolder}\", which is ignored",
        Outcome.Linked => $"works together with \"{i.WorksWith}\"",
        Outcome.Private => $"private ({i.Suggestion.Sensitive})",
        Outcome.Unreadable => $"can't tell: {i.Suggestion.File.Problem}",
        _ => "not sure",
    };
}
