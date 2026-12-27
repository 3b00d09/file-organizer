using SkiaSharp;

// Draws the app icon, a folder with a sort symbol, in every size Windows uses.
// Usage: dotnet run --project tools/MakeIcon -- src/App/app.ico
if (args.Length != 1)
{
    Console.Error.WriteLine("Say where to save the icon.");
    return 1;
}
int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
var pictures = sizes.Select(Draw).ToList();

using var file = new BinaryWriter(File.Create(args[0]));
file.Write((short)0);
file.Write((short)1); // an icon, not a cursor
file.Write((short)sizes.Length);
var start = 6 + 16 * sizes.Length;
for (var i = 0; i < sizes.Length; i++)
{
    var side = (byte)(sizes[i] % 256); // 256 is written as 0
    file.Write(side);
    file.Write(side);
    file.Write((short)0);
    file.Write((short)1);
    file.Write((short)32);
    file.Write(pictures[i].Length);
    file.Write(start);
    start += pictures[i].Length;
}
foreach (var picture in pictures) file.Write(picture);
return 0;

// Drawn on a 32 by 32 grid. The lines are placed on whole pixels, since the taskbar uses the smallest sizes.
static byte[] Draw(int size)
{
    using var bitmap = new SKBitmap(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    var scale = size / 32f;
    canvas.Scale(scale);

    using var back = new SKPaint { Color = SKColor.Parse("#194F92"), IsAntialias = true };
    using var front = new SKPaint { Color = SKColor.Parse("#3B82D6"), IsAntialias = true };
    using var line = new SKPaint { Color = SKColors.White, IsAntialias = true };

    canvas.DrawRoundRect(new SKRect(1, 4, 15, 16), 3, 3, back); // the tab
    canvas.DrawRoundRect(new SKRect(1, 7, 31, 26), 3, 3, back);
    canvas.DrawRoundRect(new SKRect(1, 10, 31, 28), 3, 3, front);

    canvas.ResetMatrix();
    float[] widths = [16, 11, 6];
    var thick = Math.Max(1, MathF.Round(2 * scale));
    var left = MathF.Round(8 * scale);
    var top = MathF.Round(19 * scale - 2.5f * thick); // three lines and two gaps, centred on the front
    foreach (var width in widths)
    {
        var round = thick > 2 ? thick / 2 : 0;
        canvas.DrawRoundRect(new SKRect(left, top, left + MathF.Round(width * scale), top + thick), round, round, line);
        top += 2 * thick;
    }
    canvas.Flush();
    using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
    return data.ToArray();
}
