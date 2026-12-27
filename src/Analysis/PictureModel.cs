using FileOrganizer.Core;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace FileOrganizer.Analysis;

/// <summary>
/// Compares a picture with short descriptions such as "a desktop wallpaper", using the SigLIP 2 model on the processor.
/// Several pictures can be compared at the same time.
/// </summary>
public sealed class PictureModel
{
    public const int Side = 224;

    /// <summary>Marks descriptions of things that don't get a folder, so that pictures of those aren't forced into one.</summary>
    private const string NoLabel = "-";
    private const int Values = 768;
    private const float Sharpness = 110; // about what the model was trained with

    private static readonly Lazy<PictureModel?> Loaded = new(Load);

    private readonly InferenceSession _session;
    private readonly IReadOnlyList<(string Label, float[] Values)> _labels;

    private PictureModel(InferenceSession session, IReadOnlyList<(string, float[])> labels) => (_session, _labels) = (session, labels);

    /// <summary>Null if the model file isn't installed or can't be used on this PC.</summary>
    public static PictureModel? TryGet() => Loaded.Value;

    private static PictureModel? Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "models", "siglip2-vision.onnx");
        if (!File.Exists(path)) return null;
        try
        {
            OrtEnv.Instance().DisableTelemetryEvents(); // Microsoft's Windows build reports usage by default
            using var options = new SessionOptions { IntraOpNumThreads = 1 }; // the app already reads several files at once
            return new(new InferenceSession(path, options), ReadLabels());
        }
        catch (Exception e) when (e is OnnxRuntimeException or DllNotFoundException or TypeInitializationException or IOException)
        {
            return null;
        }
    }

    /// <summary>How the picture looks, with the best label, or null for the label if none stands out.</summary>
    /// <param name="pixels">Red, green and blue bytes with one spare, for a picture resized to Side by Side.</param>
    public (PictureGuess? Guess, PictureLook Look) See(byte[] pixels)
    {
        const int area = Side * Side;
        var input = new float[3 * area];
        for (var i = 0; i < area; i++)
            for (var colour = 0; colour < 3; colour++) input[colour * area + i] = pixels[i * 4 + colour] / 127.5f - 1;

        using var result = _session.Run([NamedOnnxValue.CreateFromTensor("pixel_values", new DenseTensor<float>(input, [1, 3, Side, Side]))], ["pooler_output"]);
        var seen = result[0].AsEnumerable<float>().ToArray();
        var size = MathF.Sqrt(seen.Sum(v => v * v));

        for (var i = 0; i < seen.Length; i++) seen[i] /= size;

        var matches = _labels.Select(l => (l.Label, Match: Dot(l.Values, seen))).ToList();
        var best = matches.Max(m => m.Match);
        var weights = matches.Select(m => (m.Label, Weight: Math.Exp((m.Match - best) * Sharpness))).ToList();
        var total = weights.Sum(w => w.Weight);
        var shares = weights.GroupBy(w => w.Label).ToDictionary(g => g.Key, g => g.Sum(w => w.Weight) / total);
        var (label, share) = shares.MaxBy(s => s.Value);
        return (label == NoLabel || share < 0.4 ? null : new(label, share), new(seen, shares));
    }

    private static float Dot(float[] a, float[] b)
    {
        float sum = 0;
        for (var i = 0; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    // Made from picture-labels.txt by tools/MakeLabels.
    private static List<(string, float[])> ReadLabels()
    {
        using var reader = new BinaryReader(typeof(PictureModel).Assembly.GetManifestResourceStream("picture-labels.bin")!);
        var labels = new List<(string, float[])>();
        for (var left = reader.ReadInt32(); left > 0; left--)
        {
            var label = reader.ReadString();
            var values = new float[Values];
            for (var i = 0; i < Values; i++) values[i] = (float)reader.ReadHalf();
            labels.Add((label, values));
        }
        return labels;
    }
}
