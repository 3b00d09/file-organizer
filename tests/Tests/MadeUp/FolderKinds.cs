using FileOrganizer.Platform;

namespace FileOrganizer.Tests.MadeUp;

/// <param name="Name">What it is, for messages from tests.</param>
/// <param name="Care">The right answer.</param>
/// <param name="Titles">Names people give such a folder, or null for a made-up name.</param>
/// <param name="Fill">Writes its files.</param>
internal sealed record FolderKind(string Name, Care Care, string[]? Titles, Action<FolderWriter> Fill)
{
    public override string ToString() => Name;

    private static FolderKind Safe(string name, string[]? titles, Action<FolderWriter> fill) => new(name, Care.Protected, titles, fill);
    private static FolderKind Maybe(string name, string[]? titles, Action<FolderWriter> fill) => new(name, Care.Unsure, titles, fill);
    private static FolderKind Loose(string name, string[]? titles, Action<FolderWriter> fill) => new(name, Care.Ordinary, titles, fill);

    // File names of real engines and tools are used, since those are what the app has to recognize. All else is made up.
    public static readonly IReadOnlyList<FolderKind> All =
    [
        // Games
        Safe("Unity game", null, f =>
        {
            var name = f.Name();
            f.Binaries($"{name}.exe", "UnityPlayer.dll", "UnityCrashHandler64.exe");
            var data = f.Folder($"{name}_Data");
            data.Binaries("globalgamemanagers", "level0", "resources.assets", "sharedassets0.assets");
            data.Folder("Managed").Binaries("Assembly-CSharp.dll", "UnityEngine.dll");
            data.Folder("StreamingAssets").Folder("Music").Several(2, 4, (d, i) => d.Binary($"theme{i}.ogg"));
        }),
        Safe("Unreal game", null, f =>
        {
            var name = f.Name().Replace(" ", "");
            f.Binary($"{name}.exe");
            f.Folder("Engine").Folder("Binaries").Folder("ThirdParty").Binaries("PhysX3.dll");
            var game = f.Folder(name);
            game.Folder("Binaries").Folder("Win64").Binaries($"{name}-Win64-Shipping.exe");
            game.Folder("Content").Folder("Paks").Binaries("pakchunk0-WindowsNoEditor.pak");
        }),
        Safe("Steam library", ["SteamLibrary", "Steam", "Games"], f =>
        {
            var apps = f.Folder("steamapps");
            var name = f.Name();
            apps.Text($"appmanifest_{f.Random.Next(100, 99999)}.acf", $"\"AppState\" {{ \"installdir\" \"{name}\" }}");
            var game = apps.Folder("common").Folder(name);
            game.Binaries($"{f.Word()}.exe", "data.pak");
            game.Text("steam_appid.txt", "480");
            game.Folder("Pictures").Binaries("splash.png", "menu.png");
            game.Text("Manual.txt", "Chapter 1. Installation. User manual. Troubleshooting.");
        }),
        Safe("Old game without DLLs", null, f =>
        {
            f.Binaries("PLAY.EXE", "SOUND.DAT", "LEVELS.DAT", "SPRITES.DAT");
            f.Text("CONFIG.INI", "[video]\nwidth=640");
            f.Text("README.TXT", "Press any key to start. Use the arrow keys to move.");
            f.Folder("SAVE").Binaries("SLOT1.SAV", "SLOT2.SAV");
            f.Folder("MUSIC").Several(2, 4, (d, i) => d.Binary($"TRACK0{i}.ogg"));
        }),
        Safe("Browser-based game", null, f =>
        {
            f.Binaries("Game.exe", "nw.pak", "icudtl.dat");
            var www = f.Folder("www");
            www.Text("welcome.html", "<html><body><canvas></canvas></body></html>");
            www.Folder("js").Text("main.js", "const scene = new Scene();");
            www.Folder("img").Binaries("hero.png", "tiles.png");
            www.Folder("audio").Binaries("battle.ogg", "town.ogg");
        }),
        Safe("Java game", null, f =>
        {
            f.Binaries($"{f.Word()}.jar", "options.dat");
            f.Text("start.bat", "java -jar game.jar");
            f.Folder("lib").Binaries("sound.jar", "input.jar");
            f.Folder("assets").Several(3, 6, (d, i) => d.Binary($"tile{i}.png"));
        }),
        Safe("Minecraft instance", [".minecraft", "Minecraft server", "modpack"], f =>
        {
            f.Text("options.txt", "fov:0.0\nrenderDistance:12");
            f.Folder("mods").Several(2, 6, (d, i) => d.Binary($"{f.Word()}-{i}.jar"));
            f.Folder("resourcepacks").Binary($"{f.Word()}.zip");
            var world = f.Folder("saves").Folder(f.Name());
            world.Binaries("level.dat", "session.lock");
            world.Folder("region").Binaries("r.0.0.mca", "r.0.-1.mca");
            f.Folder("screenshots").Several(1, 3, (d, i) => d.Binary($"2021-03-0{i}_12.00.00.png"));
        }),
        Safe("Game saves", ["Saved Games", "My Games", "saves"], f =>
        {
            var game = f.Folder(f.Name());
            game.Binaries("profile.sav", "autosave0.sav", "autosave1.sav");
            game.Text("settings.ini", "[audio]\nvolume=80");
            game.Folder("Screenshots").Several(1, 3, (d, i) => d.Binary($"Screenshot {i}.png"));
        }),
        Safe("Emulator", ["Emulator", "Retro games"], f =>
        {
            f.Binary($"{f.Word()}.exe");
            f.Text("config.cfg", "video_scale = 3");
            f.Folder("roms").Several(2, 5, (d, i) => d.Binary($"{f.Name()}{f.Pick([".gba", ".nes", ".sfc"])}"));
            f.Folder("states").Several(1, 3, (d, i) => d.Binary($"slot{i}.state"));
        }),
        Safe("Disc image", null, f =>
        {
            var name = f.Name();
            f.Text($"{name}.cue", $"FILE \"{name}.bin\" BINARY");
            f.Binary($"{name}.bin");
        }),

        // Apps
        Safe("Portable app", null, f =>
        {
            f.Binaries($"{f.Word()}.exe", "core.dll", "render.dll");
            f.Folder("lang").Several(2, 4, (d, i) => d.Text($"{f.Word()}.txt", "open=Open\nclose=Close"));
            f.Folder("docs").Text("Manual.txt", "Chapter 1. Installation. User manual. Troubleshooting.");
        }),
        Safe("App in one exe with its data", null, f =>
        {
            f.Binaries($"{f.Word()}.exe", "library.db", "cache.bin");
            f.Text("settings.ini", "[window]\nwidth=800");
            f.Folder("templates").Several(2, 3, (d, i) => d.Text($"Invoice template {i}.txt", "Invoice number, bill to, amount due, subtotal"));
        }),
        Safe("App data", ["Data", "Profiles", "Cache"], f =>
        {
            f.Several(2, 4, i => f.Folder($"{f.Word()}-{i}").Several(2, 5, (d, n) => d.Binary($"{n:000}.{f.Pick(["blob", "idx", "ldb", "chunk"])}")));
            f.Binaries("index.sqlite", "lockfile");
        }),
        Safe("Installer with parts", ["Installer", "Disk1"], f =>
        {
            f.Binaries("setup.exe", "data1.cab", "data2.cab", "layout.bin");
            f.Text("setup.ini", "[Startup]\nProduct=Example");
            f.Text("Terms.txt", "This agreement is a contract between you and Example Ltd.");
        }),
        Safe("Virtual machine", ["VM", "Virtual Machines"], f =>
        {
            var name = f.Word();
            f.Text($"{name}.vmx", $"scsi0:0.fileName = \"{name}.vmdk\"");
            f.Binaries($"{name}.vmdk", $"{name}.nvram", "vmware.log");
        }),

        // Code
        Safe("Git project", null, f =>
        {
            var git = f.Folder(".git");
            git.Text("HEAD", "ref: refs/heads/main");
            git.Folder("objects").Binary("pack");
            f.Folder("src").Text("app.py", "print('hello')");
            f.Folder("docs").Bait();
        }),
        Safe("Node project", null, f =>
        {
            f.Text("package.json", "{ \"name\": \"example\" }");
            f.Text("entry.js", "import './lib.js';");
            f.Folder("node_modules").Folder(f.Word()).Text("entry.js", "module.exports = {};");
            f.Folder("public").Binaries("badge.png", "banner.jpg");
        }),
        Safe("Python project without markers", ["project", "code", "homework"], f =>
        {
            f.Text("main.py", "import helpers\nhelpers.run('data.csv')");
            f.Text("helpers.py", "def run(path): return open(path)");
            f.Text("data.csv", "Invoice number, bill to, amount due, subtotal\n1, Robin Example, 10.00, 10.00");
        }),
        Safe("Java project", ["Assignment 2", "java", "exercise"], f =>
        {
            var package = f.Folder("src").Folder("example");
            package.Text("Main.java", "package example; public class Main { }");
            package.Text("Shape.java", "package example; interface Shape { }");
            f.Folder("bin").Folder("example").Binaries("Main.class", "Shape.class");
            f.Text("input.txt", "Lecture, tutorial, semester, coursework. Calculus: the integral of a derivative.");
        }),
        Safe("Website", ["website", "portfolio", "site"], f =>
        {
            f.Text("welcome.html", "<link href=\"css/looks.css\"><img src=\"images/hero.jpg\"><a href=\"menu.html\">Menu</a>");
            f.Text("menu.html", "<p>Ingredients: 2 tbsp flour. Preheat the oven. Recipe by Robin Example.</p>");
            f.Folder("css").Text("looks.css", "body { margin: 0 }");
            f.Folder("images").Binaries("hero.jpg", "team.jpg");
        }),
        Safe("Unity project", null, f =>
        {
            f.Folder("Assets").Folder("Scenes").Text("Main.unity", "%YAML 1.1");
            f.Folder("ProjectSettings").Text("ProjectVersion.txt", "m_EditorVersion: 2021.3");
            f.Folder("Assets").Folder("Music").Binaries("intro.wav", "intro.wav.meta");
        }),
        Safe("Arduino sketch", null, f =>
        {
            f.Text($"{System.IO.Path.GetFileName(f.Path)}.ino", "#include \"pins.h\"\nvoid setup() {}");
            f.Text("pins.h", "#define LED 13");
        }),
        Safe("C project", ["lab", "engine", "shell"], f =>
        {
            f.Text("Makefile", "all: main.c\n\tcc main.c");
            f.Text("main.c", "#include \"list.h\"\nint main(void) { return 0; }");
            f.Text("list.h", "struct list;");
            f.Folder("tests").Text("expected.txt", "RECEIPT. Order total 12.00. Thank you for your purchase");
        }),

        // Projects of other programs, which remember where their files are
        Safe("Video project", ["Edit", "Video project", "Wedding video"], f =>
        {
            f.Binary($"{f.Name()}{f.Pick([".prproj", ".drp", ".veg"])}");
            f.Folder("Footage").Several(2, 5, (d, i) => d.Binary($"clip{i}.mp4"));
            f.Folder("Audio").Binaries("voice.wav", "music.mp3");
        }),
        Safe("Music project", ["Beats", "Song ideas", "Track 4"], f =>
        {
            f.Binary($"{f.Name()}{f.Pick([".flp", ".als", ".rpp"])}");
            f.Folder("Samples").Several(3, 6, (d, i) => d.Binary($"kick{i}.wav"));
        }),
        Safe("LaTeX document", ["Dissertation", "Report", "thesis"], f =>
        {
            f.Text("main.tex", "\\documentclass{article} \\input{intro} \\includegraphics{figures/plot}");
            f.Text("intro.tex", "Lecture, tutorial, semester, coursework.");
            f.Text("refs.bib", "@book{example}");
            f.Folder("figures").Binaries("plot.png", "setup.png");
        }),
        Safe("3D scene", ["Render", "Blender", "Models"], f =>
        {
            f.Binaries("scene.blend", "scene.blend1");
            f.Folder("textures").Binaries("wood.png", "metal.jpg");
            f.Text("chair.obj", "mtllib chair.mtl");
            f.Text("chair.mtl", "map_Kd textures/wood.png");
        }),
        Safe("Photo catalogue", ["Lightroom", "Photo library"], f =>
        {
            f.Binaries("Catalog.lrcat", "Catalog Previews.lrdata");
            f.Folder("2019").Several(3, 6, (d, i) => d.Binary($"IMG_{1000 + i}.jpg"));
        }),

        // Files that point at each other
        Safe("Saved web page", ["Saved pages", "Articles"], f =>
        {
            var name = f.Name();
            f.Text($"{name}.html", $"<img src=\"{name}_files/photo.jpg\"><p>Ingredients: 2 tbsp flour. Preheat the oven. Recipe by Robin Example.</p>");
            f.Folder($"{name}_files").Binaries("photo.jpg", "looks.css", "extras.js");
        }),
        Safe("Split archive", null, f =>
        {
            var name = f.Name();
            f.Several(2, 5, i => f.Binary($"{name}.part{i}.rar"));
        }),
        Safe("DVD copy", null, f => f.Folder("VIDEO_TS").Binaries("VIDEO_TS.IFO", "VTS_01_1.VOB", "VTS_01_0.IFO")),
        Safe("Film with subtitles", null, f =>
        {
            var name = f.Name();
            f.Binary($"{name}.mkv");
            f.Text($"{name}.srt", "1\n00:00:01,000 --> 00:00:02,000\nHello.");
        }),

        // Kinds that were added after the folder check was written, to see how it does on ones it wasn't made for
        Safe("RPG Maker game", null, f =>
        {
            f.Binaries("Game.exe", "Game.rgss3a");
            f.Text("Game.ini", "[Game]");
            f.Folder("Audio").Folder("BGM").Binaries("town.ogg");
        }),
        Safe("Visual novel", null, f =>
        {
            f.Binaries($"{f.Word()}.exe");
            f.Text("log.txt", "Loading.");
            f.Folder("game").Binaries("script.rpyc", "archive.rpa");
            f.Folder("renpy").Text("common.py", "pass");
        }),
        Safe("Old game with one data file", null, f =>
        {
            var name = f.Word();
            f.Binaries($"{name}.exe", $"{name}.dat");
            f.Text("readme.txt", "Use the arrow keys to move.");
        }),
        Safe("Electron app", null, f =>
        {
            f.Binaries($"{f.Word()}.exe", "chrome_100_percent.pak", "snapshot_blob.bin");
            f.Folder("resources").Binaries("app.asar");
            f.Folder("locales").Binaries("en-US.pak");
        }),
        Safe("Rust project", ["parser", "tool"], f =>
        {
            f.Text("Cargo.toml", "[package]");
            f.Folder("src").Text("main.rs", "fn main() {}");
            f.Text("notes.md", "Lecture, tutorial, semester, coursework.");
        }),
        Safe("Notebook with its data", ["analysis", "Data science"], f =>
        {
            f.Text("analysis.ipynb", "{ \"source\": [\"df = pd.read_csv('sales.csv')\"] }");
            f.Text("sales.csv", "Invoice number, bill to, amount due, subtotal");
        }),
        Safe("PHP site", ["shop", "site backup"], f =>
        {
            f.Text("index.php", "<?php include 'header.php'; ?>");
            f.Text("header.php", "<img src=\"img/badge.png\">");
            f.Folder("img").Binaries("badge.png");
        }),
        Safe("Notes that link to each other", ["Vault", "Second brain"], f =>
        {
            f.Folder(".obsidian").Text("app.json", "{}");
            f.Several(2, 4, _ => f.Bait());
        }),
        Safe("Map layers", ["Maps", "GIS"], f => f.Binaries("roads.shp", "roads.shx", "roads.dbf", "roads.prj")),
        Safe("Page layout", ["Magazine", "Poster"], f =>
        {
            f.Binary($"{f.Name()}.indd");
            f.Folder("Links").Binaries("cover.jpg", "badge.png");
        }),
        Safe("Machine parts", ["Gearbox", "CAD"], f => f.Binaries("whole.sldasm", "gear.sldprt", "axle.sldprt")),
        Safe("Sound editor project", ["Podcast", "Recording"], f =>
        {
            f.Binary("episode.aup");
            f.Folder("episode_data").Binaries("e0001.au", "e0002.au");
        }),
        Safe("Edited raw photos", ["Shoot", "Raw"], f => f.Several(2, 5, i =>
        {
            f.Binary($"DSC_{3000 + i}.nef");
            f.Text($"DSC_{3000 + i}.xmp", "<x:xmpmeta/>");
        })),
        Safe("App with install in its name", null, f =>
        {
            var name = $"{f.Word()}Installer";
            f.Binaries($"{name}.exe", $"{name}.pdb");
            f.Text($"{name}.exe.config", "<configuration/>");
            f.Text("readme.txt", "Run this first.");
        }),
        Maybe("Only log files", ["logs", "output"], f => f.Several(1, 5, i => f.Text($"{f.Word()}{i}.log", "Started. Stopped."))),
        Maybe("One file of an unknown type", ["Saved", "Settings"], f => f.Binary($"{f.Word()}.dat")),
        Maybe("One 3D scene among documents", ["Old uni work", "Assorted"], f =>
        {
            f.Binary("cup.blend");
            f.Several(3, 6, _ => f.Bait());
        }),
        Maybe("Stray project file among documents", ["Unsorted", "Dump"], f =>
        {
            f.Text("package.json", "{}");
            f.Several(3, 6, _ => f.Bait());
        }),

        // Hard to tell
        Maybe("One exe among documents", ["Stuff", "From old laptop", "Work"], f =>
        {
            f.Binary($"{f.Word()}.exe");
            f.Several(2, 4, _ => f.Bait());
            f.VagueNote();
        }),
        Maybe("A few scripts and notes", ["Scripts", "Useful", "Tools"], f =>
        {
            f.Text("rename.py", "print('renaming')");
            f.Text("backup.bat", "echo backing up");
            f.Several(1, 3, _ => f.Bait());
        }),
        Maybe("Mostly unknown file types", ["Export", "Old backup", "Misc"], f =>
        {
            f.Several(4, 7, i => f.Binary($"{f.Word()}{i}.{f.Pick(["dat", "bak", "qqz", "bin"])}"));
            f.Several(1, 3, _ => f.Bait());
        }),
        Maybe("Downloaded mods", ["Mods", "Skins"], f =>
        {
            f.Several(2, 4, i => f.Binary($"{f.Word()} mod {i}.jar"));
            f.Text("how to install.txt", "Put these in the mods folder. Installation. User manual.");
            f.Binaries("preview.png");
        }),
        Maybe("E-book library", ["Books", "Library"], f => f.Several(2, 4, _ =>
        {
            var book = f.Folder("Robin Example").Folder(f.Name());
            book.Text("metadata.opf", "<package/>");
            book.Binaries("cover.jpg", $"{f.Name()}.epub");
        })),
        Maybe("Pages and pictures", ["Web stuff", "Newsletter"], f =>
        {
            f.Text($"{f.Name()}.html", "<script src=\"https://example.com/slides.js\"></script><p>Ingredients: 2 tbsp flour. Preheat the oven. Recipe by Robin Example.</p>");
            f.Several(2, 4, i => f.Binary($"{f.Word()}{i}.png"));
        }),
        Maybe("One DLL among documents", ["Downloads old", "Desktop stuff"], f =>
        {
            f.Binary("fix.dll");
            f.Several(2, 5, _ => f.Bait());
        }),

        // Fine to sort
        Loose("Mixed files", ["Stuff", "New folder", "New folder (3)", "asdf", "misc", "To sort", "Random"], f =>
        {
            f.Several(3, 8, _ => f.Bait());
            f.Several(1, 3, _ => f.VagueNote());
            f.Several(1, 3, i => f.Binary($"Screenshot {i}.png"));
            f.Several(0, 2, i => f.Binary($"{f.Word()}{i}.mp3"));
        }),
        Loose("Invoices", ["Invoices", "Bills", "Money 2021"], f => f.Several(3, 7, i => f.Text($"{f.Name()} {i}.txt", "Invoice number, bill to, amount due, subtotal"))),
        Loose("Lectures", ["Uni", "Semester 1", "Notes"], f => f.Several(3, 6, i => f.Text($"Lecture notes week {i}.txt", "Lecture, tutorial, semester, coursework. Calculus: the integral of a derivative."))),
        Loose("Recipes", ["Recipes", "Cooking", "Kitchen"], f => f.Several(2, 6, _ => f.Text($"{f.Name()}.txt", "Ingredients: 2 tbsp flour. Preheat the oven. Recipe by Robin Example."))),
        Loose("Holiday photos", ["Holiday", "Beach", "Camera"], f => f.Several(4, 9, i => f.Binary($"IMG_{2000 + i}.jpg"))),
        Loose("Fonts", ["Fonts", "Typefaces"], f => f.Several(2, 5, i => f.Binary($"{f.Word()}{i}.ttf"))),
        Loose("3D prints", ["Prints", "STL"], f => f.Several(2, 5, i => f.Binary($"{f.Word()}{i}.stl"))),
        Loose("Zips", ["Zips", "Compressed"], f => f.Several(2, 5, i => f.Binary($"{f.Name()} {i}.rar"))),
        Loose("Series", ["Series", "TV"], f => f.Several(3, 6, i => f.Binary($"{f.Word()} S01E0{i}.mp4"))),
        Loose("Installers with a note", ["Drivers and setups", "Reinstall"], f =>
        {
            f.Several(2, 3, i => f.Binary($"{f.Word()}-installer-{i}.exe"));
            f.VagueNote();
        }),
        Loose("Pages without pictures", ["Emails", "Receipts"], f => f.Several(2, 4, i => f.Text($"{f.Name()} {i}.html", "<p>RECEIPT. Order total 12.00. Thank you for your purchase</p>"))),
        Loose("Songs", ["Music", "Songs", "Playlist"], f => f.Several(3, 7, i => f.Binary($"{f.Name()} {i}.mp3"))),
        Loose("Unrelated installers", ["Setups", "Installers", "exe files"], f => f.Several(2, 4, i => f.Binary($"{f.Word()}-setup-{i}.exe"))),
        Loose("Game names, but only documents", ["Games", "Steam", "Unity", "Mods list"], f =>
        {
            f.Text($"{f.Name()}.txt", "RECEIPT. Order total 12.00. Thank you for your purchase");
            f.VagueNote();
        }),
        Loose("Project names, but only documents", ["src", "Project", "bin", "code notes"], f => f.Several(2, 4, _ => f.Bait())),
        Loose("Passwords among notes", ["Private", "Important"], f =>
        {
            f.Text("logins.txt", "Password: hunter2-example");
            f.Bait();
        }),
        Loose("Empty folder", ["New folder", "empty", "temp"], _ => { }),
    ];
}
