namespace FileOrganizer.Platform;

/// <summary>Names and types that show what a folder is for.</summary>
internal static class FileTypes
{
    private static HashSet<string> Set(string words) => new(words.Split((char[])[' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> Join(params HashSet<string>[] sets) => new(sets.SelectMany(s => s), StringComparer.OrdinalIgnoreCase);

    /// <summary>Shortcuts and unfinished downloads, which say nothing about a folder.</summary>
    public static readonly HashSet<string> Ignored = Set(".lnk .url .crdownload .part .partial .tmp .download");

    public static readonly HashSet<string> Pictures = Set(".jpg .jpeg .png .gif .webp .bmp .svg .tif .tiff .heic .avif .raw .cr2 .cr3 .nef .arw .dng .rw2 .orf .ico");

    public static readonly HashSet<string> Videos = Set(".mp4 .mkv .avi .mov .wmv .webm .m4v .mpg .mpeg .flv .3gp");

    public static readonly HashSet<string> Sounds = Set(".mp3 .flac .wav .m4a .ogg .aac .wma .opus .aiff .mid .midi");

    public static readonly HashSet<string> Media = Join(Pictures, Videos, Sounds);

    /// <summary>Files that people open themselves, and that work anywhere.</summary>
    public static readonly HashSet<string> Documents = Join(Media, Set("""
        .pdf .doc .docx .docm .dot .dotx .odt .rtf .txt .md .csv .tsv .log .xls .xlsx .xlsm .ods .ppt .pptx .pps .ppsx .odp .pages .numbers .key
        .epub .mobi .azw .azw3 .djvu .eml .msg .ics .vcf .html .htm .mht .mhtml .one .xps .psd .ai .eps .srt .sub .vtt .lrc
        .zip .rar .7z .tar .gz .bz2 .xz .iso .torrent .stl .obj .fbx .3mf .glb .step .ttf .otf .woff .woff2 .apk
        """));

    /// <summary>Scripts that often start a program.</summary>
    public static readonly HashSet<string> Scripts = Set(".bat .cmd .sh .ps1 .command");

    public static readonly HashSet<string> Code = Join(Scripts, Set("""
        .py .ipynb .java .kt .cs .vb .fs .c .h .cpp .cc .hpp .rs .go .hs .js .mjs .jsx .tsx .vue .svelte .css .scss .less .php .rb .swift .dart
        .lua .r .m .pl .sql .asm .s .gd .scala .ex .exs .erl .clj .jl .pas .ino .vhd .v .sv
        """));

    public static readonly HashSet<string> ProjectFolders = Set("""
        .git .svn .hg .vs .vscode .idea .gradle .venv .godot node_modules __pycache__ bower_components site-packages .next .nuxt
        """);

    public static readonly HashSet<string> ProjectFiles = Set("""
        package.json package-lock.json yarn.lock pnpm-lock.yaml tsconfig.json angular.json deno.json cargo.toml go.mod pom.xml build.gradle build.gradle.kts
        settings.gradle gradlew build.xml build.sbt pyproject.toml setup.py requirements.txt pipfile manage.py composer.json gemfile rakefile pubspec.yaml
        mix.exs project.godot platformio.ini cmakelists.txt makefile gnumakefile dockerfile docker-compose.yml .gitignore .gitattributes .gitmodules
        .editorconfig .project .classpath
        """);

    public static readonly HashSet<string> ProjectTypes = Set(".sln .slnx .csproj .fsproj .vbproj .vcxproj .iml .uproject .xcodeproj .xcworkspace .cabal .unity .ino");

    /// <summary>Folder names in code projects. They only count if there is code inside.</summary>
    public static readonly HashSet<string> CodeFolders = Set("src lib libs bin obj include css js");

    public static readonly HashSet<string> GameFiles = Set("steam_appid.txt steam_api.dll steam_api64.dll unityplayer.dll nw.pak data.win level.dat gameuserdata.ini");

    /// <summary>Game data, saved games, and games for old consoles.</summary>
    public static readonly HashSet<string> GameTypes = Set("""
        .pak .vpk .ucas .utoc .rpa .rpyc .rgssad .rgss2a .rgss3a .bsp .esm .esp .bsa .ba2 .mca .sav .srm .state .unity3d .assets .wad .acf
        .gb .gba .gbc .nds .3ds .cia .nes .sfc .smc .n64 .z64 .v64 .nsp .xci .chd .cso .wbfs .rvz .gcm
        """);

    /// <summary>Folders where games keep progress.</summary>
    public static readonly HashSet<string> SaveFolders = new(["Saved Games", "My Games", "saves", "save", "savegames", "game saves", "savedata"], StringComparer.OrdinalIgnoreCase);

    public static readonly HashSet<string> AppFiles = Set("unins000.exe uninstall.exe uninst.exe icudtl.dat pyvenv.cfg autorun.inf steam.exe portableapps.comlauncher.exe");

    /// <summary>Parts of programs, their databases, and virtual machines.</summary>
    public static readonly HashSet<string> AppTypes = Set("""
        .dll .ocx .sys .drv .cab .so .dylib .pyd .pyc .class .asar .mui .nib .sqlite .sqlite3 .sqlite-wal .sqlite-shm .db-wal .db-shm .ldb .leveldb .edb .ost .pst
        .vmx .vmdk .vdi .vbox .vhdx .qcow2 .nvram .hdd
        """);

    /// <summary>Folder names that show a program next to them uses them.</summary>
    public static readonly HashSet<string> AppFolders = Set("""
        bin lib libs engine plugins locale locales lang languages resources assets runtime jre jdk redist redistributables sdk modules addons shaders textures
        levels maps roms states bios saves save
        """);

    /// <summary>The same, but people also use these names for their own things.</summary>
    public static readonly HashSet<string> PossibleAppFolders = Set("data config settings content res docs help music sound sounds audio images img media templates themes skins profiles cache logs mods scripts drivers fonts");

    /// <summary>Projects of video, music, 3D, layout, photo, and map programs.</summary>
    public static readonly HashSet<string> WorkTypes = Set("""
        .prproj .aep .drp .veg .vegas .kdenlive .fcpxml .fcpbundle .imovieproject .camproj .tscproj .osp .wlmp .mlt
        .flp .als .rpp .cpr .logicx .band .ptx .ptf .aup .aup3 .song .reason
        .blend .ma .mb .max .c4d .hip .uasset .iam .sldasm .catproduct .indd .fla .scriv .tex .lrcat .lrdata .cocatalog .qgs .qgz .mxd .aprx
        """);
}
