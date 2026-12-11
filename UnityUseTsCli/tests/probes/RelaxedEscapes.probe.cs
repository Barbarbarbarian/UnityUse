#:property TargetFramework=net10.0
// Measures which BMP code points the C# CLI's relaxed re-write path still escapes
// (UnityCommandBase.EmitRawJsonIfEnabled: JsonElement.WriteTo through an
// Utf8JsonWriter with UnsafeRelaxedJsonEscaping). Its output feeds
// src/relaxedEscapes.ts — see that file's header for the whole procedure.
//
//   dotnet run tests/probes/RelaxedEscapes.probe.cs | node tests/generate-relaxed-escapes.ts
//
// Must run on the .NET runtime the C# engine bundles (net10.0): which code points
// count as unassigned is a property of the runtime's Unicode tables.
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

var codePoints = Enumerable.Range(0x80, 0xFF80).Where(c => c < 0xD800 || c > 0xDFFF).ToArray();
var options = new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
var escaped = new List<int>();
foreach (var chunk in codePoints.Chunk(0x800))
{
    var sb = new StringBuilder("[");
    for (int i = 0; i < chunk.Length; i++)
    {
        if (i > 0) sb.Append(',');
        sb.Append("\"\\u").Append(chunk[i].ToString("X4")).Append('"');
    }
    sb.Append(']');
    using var doc = JsonDocument.Parse(sb.ToString());
    int index = 0;
    foreach (var element in doc.RootElement.EnumerateArray())
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, options)) element.WriteTo(writer);
        string written = Encoding.UTF8.GetString(ms.ToArray());
        if (written.StartsWith("\"\\u", StringComparison.Ordinal)) escaped.Add(chunk[index]);
        index++;
    }
}

int? rangeStart = null, prev = null;
foreach (var codePoint in escaped.Append(0x110000))
{
    if (rangeStart is null) { rangeStart = codePoint; prev = codePoint; continue; }
    if (codePoint == prev + 1) { prev = codePoint; continue; }
    Console.WriteLine($"range {rangeStart.Value:X4}-{prev!.Value:X4}");
    rangeStart = codePoint;
    prev = codePoint;
}
