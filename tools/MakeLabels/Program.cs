using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

// Turns the descriptions in picture-labels.txt into numbers that the app can compare with a picture.
// Usage: dotnet run --project tools/MakeLabels -- <folder with text_model_quantized.onnx and tokenizer.json> src/Analysis
if (args.Length != 2) return Fail("Say where the text model is, and where picture-labels.txt is.");
const int length = 64;
var (model, target) = (args[0], args[1]);
OrtEnv.Instance().DisableTelemetryEvents();

using var file = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(model, "tokenizer.json")));
var words = file.RootElement.GetProperty("model");
var ids = words.GetProperty("vocab").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt64());
var order = words.GetProperty("merges").EnumerateArray()
    .Select((m, i) => (Pair: (m[0].GetString()!, m[1].GetString()!), i)).ToDictionary(m => m.Pair, m => m.i);

using var text = new InferenceSession(Path.Combine(model, "text_model_quantized.onnx"));
using var output = new BinaryWriter(File.Create(Path.Combine(target, "picture-labels.bin")));
var prompts = File.ReadLines(Path.Combine(target, "picture-labels.txt")).Where(l => l.Length > 0)
    .Select(l => l.Split('|')).SelectMany(p => p[1..].Select(d => (Label: p[0], Description: d))).ToList();
output.Write(prompts.Count);
foreach (var (label, description) in prompts)
{
    using var result = text.Run([NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(Tokens(description), [1, length]))], ["pooler_output"]);
    var values = result.First().AsEnumerable<float>().ToArray();
    var size = MathF.Sqrt(values.Sum(v => v * v));
    output.Write(label);
    foreach (var v in values) output.Write((Half)(v / size));
}
Console.WriteLine($"Wrote {prompts.Count} descriptions.");
return 0;

// Joins letters into the model's word pieces, always taking the most common pair first.
long[] Tokens(string description)
{
    var pieces = description.ToLowerInvariant().Replace(' ', '\u2581').Select(c => c.ToString()).ToList();
    while (true)
    {
        var (best, at) = (int.MaxValue, -1);
        for (var i = 0; i + 1 < pieces.Count; i++)
            if (order.TryGetValue((pieces[i], pieces[i + 1]), out var rank) && rank < best) (best, at) = (rank, i);
        if (at < 0) break;
        pieces[at] += pieces[at + 1];
        pieces.RemoveAt(at + 1);
    }
    const long end = 1, padding = 0;
    return [.. pieces.Select(p => ids[p]), end, .. Enumerable.Repeat(padding, length - pieces.Count - 1)];
}

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    return 1;
}
