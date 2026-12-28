namespace FileOrganizer.Platform;

/// <summary>Names and types that show what a folder is for.</summary>
internal static class FileTypes
{
    private static HashSet<string> Set(string words) => new(words.Split((char[])[' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> Join(params HashSet<string>[] sets) => new(sets.SelectMany(s => s), StringComparer.OrdinalIgnoreCase);

    /// <summary>Shortcuts and unfinished downloads, which say nothing about a folder.</summary>
    public static readonly HashSet<string> Ignored = Set(".lnk .url .crdownload .part .partial .tmp .download");

    public static readonly HashSet<string> Pictures = Set(".jpg .jpeg .png .gif .webp .bmp .svg .tif .tiff .heic .avif .raw .cr2 .cr3 .nef .arw .dng .rw2 .orf .raf .pef .srw .3fr .iiq .x3f .ico .heif .jfif");

    public static readonly HashSet<string> Videos = Set(".mp4 .mkv .avi .mov .wmv .webm .m4v .mpg .mpeg .flv .3gp .mts .m2ts");

    public static readonly HashSet<string> Sounds = Set(".mp3 .flac .wav .m4a .ogg .aac .wma .opus .aiff .mid .midi .m4b .m4r .amr .dss");

    public static readonly HashSet<string> Media = Join(Pictures, Videos, Sounds);

    /// <summary>Files that people open themselves, and that work anywhere.</summary>
    public static readonly HashSet<string> Documents = Join(Media, Set("""
        .pdf .doc .docx .docm .dot .dotx .odt .rtf .txt .md .csv .tsv .log .xls .xlsx .xlsm .ods .ppt .pptx .pps .ppsx .odp .pages .numbers .key
        .epub .mobi .azw .azw3 .djvu .eml .msg .ics .vcf .html .htm .mht .mhtml .one .xps .psd .ai .eps .srt .sub .vtt .lrc
        .cbz .cbr .cb7 .fb2 .kra .xcf .clip .mscz .gp5 .gpx .fit .ofx .qif .pub .vsd .vsdx .wps .wpd .gdoc .gsheet .gslides .dwg .skp .ass .ovpn
        .notebook .flipchart .cdr .kml .kmz .tcx .sb3 .pes .dst .dxf .gcode .ggb .procreate .abr .lrtemplate
        .zip .rar .7z .tar .gz .bz2 .xz .iso .torrent .stl .obj .fbx .3mf .glb .step .ttf .otf .woff .woff2 .apk
        """));

    /// <summary>Documents that people write, and that apps don't come with in large numbers.</summary>
    public static readonly HashSet<string> Papers = Set(".pdf .doc .docx .odt .xls .xlsx .ods .ppt .pptx .odp");

    /// <summary>Small files that cameras, phones, and invoices put next to a file with the same name.</summary>
    public static readonly HashSet<string> Companions = Set(".xmp .aae .thm .lrv .xml .json .p7s");

    /// <summary>Settings, which often name the pictures and sounds next to them.</summary>
    public static readonly HashSet<string> Settings = Set(".ini .cfg .conf .config .json .xml .yaml .yml .toml .plist .db .dat .lst");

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
        settings.gradle gradlew build.xml build.sbt pyproject.toml setup.py pipfile manage.py composer.json gemfile rakefile pubspec.yaml
        mix.exs project.godot platformio.ini cmakelists.txt makefile gnumakefile dockerfile docker-compose.yml .gitignore .gitattributes .gitmodules
        .editorconfig .project .classpath
        """);

    public static readonly HashSet<string> ProjectTypes = Set(".sln .slnx .csproj .fsproj .vbproj .vcxproj .iml .uproject .xcodeproj .xcworkspace .cabal .unity .ino");

    /// <summary>Folders with one of these endings are really a single thing, made by an app.</summary>
    public static readonly HashSet<string> Packages = Set("""
        .app .xcodeproj .xcworkspace .photoslibrary .aplibrary .photolibrary .tvlibrary .musiclibrary .logicx .band .fcpbundle .imovielibrary .imovieproject
        .lrdata .cocatalog .scriv .sparsebundle .pvm .utm .rtfd
        """);

    /// <summary>Folder names in code projects. They only count if there is code inside.</summary>
    public static readonly HashSet<string> CodeFolders = Set("src lib libs bin obj include");

    /// <summary>The same, but people also use these names for their own things.</summary>
    public static readonly HashSet<string> PossibleCodeFolders = Set("css js code scripts notebooks prototypes");

    /// <summary>Folders that hold parts of what is next to them. Doubt about a folder also covers these inside it.</summary>
    public static readonly HashSet<string> PartFolders = Set("""
        data dataset datasets input inputs output outputs asset assets static public template templates view views partials includes html www res resource resources
        image images img imgs pictures pics icons sprites graphics figures figs plots textures tex texture skins materials models meshes
        media sound sounds audio sfx voice voices characters samples fonts links uploads js css lib libs src source
        """);

    /// <summary>
    /// Types that name other files they need, or that only make sense with them. One is enough for doubt, however
    /// many ordinary files are next to it.
    /// </summary>
    public static readonly HashSet<string> KeyTypes = Set("""
        .osu .sm .ssc .chart .toc .kn5 .sfz .mmp .mmpz .wfp .afpub .sla .pto .pmx .pmd .dae .scad .kicad_pro .kicad_sch .kicad_pcb .tmx .tmj .atlas .skel
        .cwp .rvt .btw .pbix .do .rmd .qmd .twb .lyx .enl .qbw .qdf .eaf .ahk .cos .qxp .pds .sesx .dspreset .nki .ged .wbpj .psx .sps .slx .zpl .mswmm .vpj .dssfilelist
        """);

    /// <summary>Projects that are written, not recorded or drawn. They use pictures next to them, but not songs or videos.</summary>
    public static readonly HashSet<string> WrittenTypes = Set(".tex .lyx .rmd .qmd .do .scriv .enl .qbw .qdf .sps .twb .pbix .btw .ahk");

    /// <summary>Files that stand for everything in the folder they are in, at any depth.</summary>
    public static readonly HashSet<string> KeyFiles = Set("""
        notebook.zim digikam4.db draft_content.json draft_meta_info.json addon.xml fxmanifest.lua catalog1.edb
        dicomdir vault.cryptomator masterkey.cryptomator pack.mcmeta workspace.mel hugo.toml imsmanifest.xml acqus _config.yml mkdocs.yml
        """);

    /// <summary>Types the app doesn't know that have nothing to do with the pictures or sounds next to them.</summary>
    public static readonly HashSet<string> Strays = Set(".torrent .nfo .sfv .md5 .sha1 .sha256 .bak .old .nomedia .inf");

    /// <summary>Catalogs that remember where photos are, usually in the folders next to their own.</summary>
    public static readonly HashSet<string> PhotoCatalogs = Set(".lrcat .cocatalogdb");

    /// <summary>Folders where people keep installers of different apps.</summary>
    public static readonly HashSet<string> InstallerFolders = Set("setups installers programs software downloads");

    /// <summary>Folders of media that a project in the folder next to them often uses.</summary>
    public static readonly HashSet<string> MediaFolders = Set("clips clip songs music footage video videos photos stock recordings voiceover");

    /// <summary>Folders that only occur together in one kind of thing, and what that is.</summary>
    public static readonly (HashSet<string> Names, string Reason)[] FolderSets =
    [
        (Set("About Defs"), "it looks like a mod for a game"),
        (Set("Workshop Images Models"), "it looks like a mod for a game"),
        (Set("logseq pages"), "it looks like a set of notes that belong together"),
        (Set("Configuration Data"), "it looks like a backup"),
        (Set("Databases Media"), "it looks like a backup"),
        (Set("themes uploads"), "it looks like a website"),
        (Set("plugins uploads"), "it looks like a website"),
        (Set("annotations images"), "it looks like data for a program"),
        (Set("labels images"), "it looks like data for a program"),
        (Set("train val"), "it looks like data for a program"),
        (Set("train test"), "it looks like data for a program"),
        (Set("PIONEER"), "a DJ program keeps track of its songs"),
        (Set("_Serato_"), "a DJ program keeps track of its songs"),
        (Set("META-INF"), "it looks like an unpacked book or app"),
        (Set("source textures"), "it looks like a 3D model"),
        (Set("meshes textures"), "it looks like a mod for a game"),
    ];

    public static readonly HashSet<string> GameFiles = Set("steam_appid.txt steam_api.dll steam_api64.dll unityplayer.dll nw.pak data.win level.dat gameuserdata.ini");

    /// <summary>Game data, saved games, and games for old consoles.</summary>
    public static readonly HashSet<string> GameTypes = Set("""
        .pak .vpk .ucas .utoc .rpa .rpyc .rgssad .rgss2a .rgss3a .bsp .esm .esp .bsa .ba2 .mca .sav .srm .state .unity3d .assets .wad .acf
        .gb .gba .gbc .nds .3ds .cia .nes .sfc .smc .n64 .z64 .v64 .nsp .xci .chd .cso .wbfs .rvz .gcm
        """);

    /// <summary>Folders where games keep progress.</summary>
    public static readonly HashSet<string> SaveFolders = new(["Saved Games", "My Games", "savegames", "game saves", "savedata"], StringComparer.OrdinalIgnoreCase);

    /// <summary>The same, but people also use these names for things they want to keep.</summary>
    public static readonly HashSet<string> PossibleSaveFolders = Set("saves save");

    public static readonly HashSet<string> AppFiles = Set("unins000.exe uninstall.exe uninst.exe icudtl.dat pyvenv.cfg steam.exe portableapps.comlauncher.exe");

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
