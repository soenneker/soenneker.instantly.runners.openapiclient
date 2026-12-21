using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Soenneker.Utils.File.Abstract;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Soenneker.Instantly.Runners.OpenApiClient.Utils;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(JsonNode))]
internal partial class SpecificationJsonContext : JsonSerializerContext
{
    internal static async ValueTask<JsonNode> Read(IFileUtil files, string path, CancellationToken token)
    {
        await using FileStream stream = files.OpenRead(path);
        int first = stream.ReadByte();
        stream.Position = 0;
        // Keep BOM-based UTF-16 and UTF-32 decoding on the text reader path.
        if (first is 0xff or 0xfe or 0)
            return System.Text.Json.Nodes.JsonNode.Parse(await files.Read(path, cancellationToken: token))!;

        return (await System.Text.Json.Nodes.JsonNode.ParseAsync(stream, cancellationToken: token))!;
    }

    internal static ValueTask Write(IFileUtil files, string path, JsonNode root, CancellationToken token)
    {
        return files.WriteAtomically(path,
            (stream, ct) => new ValueTask(JsonSerializer.SerializeAsync(stream, root, Default.JsonNode, ct)), cancellationToken: token);
    }
}
