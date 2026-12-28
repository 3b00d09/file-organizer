# File Organizer

A desktop app that sorts a messy folder by what its files contain, not just their names or types. Pick a folder, choose how cautious to be, and click **Organize**. Everything runs on your own machine, and any move can be undone.

**Status:** early. The app can sort the loose files in a folder, and the files inside folders you tick, and undo it. The name is a placeholder.

## Download

Get `FileOrganizer.exe` from the [latest release](https://github.com/3b00d09/file-organizer/releases/latest) and open it. It needs 64-bit Windows 10 (1809) or later, and nothing else has to be installed.

The app isn't signed yet, so Windows may warn about it the first time. Choose **More info**, then **Run anyway**.

To build that file yourself, run `powershell -ExecutionPolicy Bypass -File tools/publish.ps1`.

## Main ideas

- **Local only.** No cloud AI, uploads, accounts, or telemetry.
- **Light enough for ordinary laptops.** It must work without a dedicated GPU.
- **Automatic, but reversible.** No approval for each move, with undo for one file, a folder, or a whole run.
- **Cautious by design.** Files it isn't sure about stay where they are.

Windows comes first, with Mac planned for later.

## Try it

Needs the .NET 10 SDK. It sorts loose files, and only touches what is already inside a folder if you ask it to. Files can go into fitting folders you already have.

To sort pictures by what they show, download the picture model once (90 MB). The app works without it, but then only uses their text and type.

```powershell
powershell -ExecutionPolicy Bypass -File tools/get-model.ps1
```

Open the app:

```powershell
dotnet run --project src/App
```

Or use the command line. See the plan without moving anything:

```powershell
dotnet run --project src/Cli -- preview "$HOME\Downloads"
```

Move the files:

```powershell
dotnet run --project src/Cli -- organize "$HOME\Downloads"
```

Put them all back:

```powershell
dotnet run --project src/Cli -- undo
```

- `--mode conservative`, `balanced` (default), or `aggressive` works with `preview` and `organize`.
- `--inside "Old stuff"` also sorts the files inside that folder. Use it more than once for more folders. Folders that end up empty are removed, and undo brings them back.
- `--csv local-data/report.csv` saves a preview as a new sheet. Keep reports in `local-data/`, which Git ignores.
- `history` lists past runs, and `undo 3` reverses run 3.
- The undo history is in `.file-organizer` in your user folder. Deleting it removes the ability to undo.
- Undo is not a backup. Files edited after they were moved are left where they are.

## Tests

```powershell
dotnet test
```

They only use made-up files in temporary folders. Never add real files or real file names to them.

## Planned stack

C# on .NET 10, Avalonia for the interface, SQLite for history and cache, and ONNX Runtime for local AI models.

## Credits

Pictures are recognized with [SigLIP 2](https://huggingface.co/google/siglip2-base-patch16-224) by Google, under the Apache 2.0 license.

## Docs

- [Spec](docs/spec.md)
