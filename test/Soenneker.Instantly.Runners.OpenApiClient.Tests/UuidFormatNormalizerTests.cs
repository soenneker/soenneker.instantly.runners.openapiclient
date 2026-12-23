using Soenneker.Utils.MemoryStream;
using Microsoft.Extensions.Logging.Abstractions;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Soenneker.Utils.File.Abstract;
using Soenneker.Utils.File.Registrars;
using System.Threading.Tasks;
using Soenneker.Instantly.Runners.OpenApiClient.Utils;
using System.Threading;

namespace Soenneker.Instantly.Runners.OpenApiClient.Tests;

public sealed class UuidFormatNormalizerTests
{
    private static readonly IFileUtil _files = new Soenneker.Utils.File.FileUtil(NullLogger<Soenneker.Utils.File.FileUtil>.Instance, new MemoryStreamUtil());

    [Test]
    public async ValueTask Normalize_preserves_non_ascii_examples_across_encodings(CancellationToken cancellationToken)
    {
        await using ServiceProvider services = new ServiceCollection().AddLogging().AddFileUtilAsSingleton().BuildServiceProvider();
        var normalizer = new UuidFormatNormalizer(services.GetRequiredService<IFileUtil>());
        string path = Path.GetTempFileName();
        try
        {
            const string json = """{"format":"uuid","example":"café"}""";
            foreach (Encoding encoding in new Encoding[] { new UTF8Encoding(false), Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32 })
            {
                await File.WriteAllTextAsync(path, json, encoding, cancellationToken);
                int changed = await normalizer.Normalize(path, cancellationToken);
                await Assert.That(changed).IsEqualTo(1);
                JsonNode result = JsonNode.Parse(await _files.Read(path, cancellationToken: cancellationToken))!;
                await Assert.That(result["format"]).IsNull();
                await Assert.That(result["example"]!.GetValue<string>()).IsEqualTo("café");
            }
        }
        finally
        {
            await _files.Delete(path);
        }
    }

    [Test]
    public async ValueTask RemoveUuidFormats_should_remove_uuid_formats_only(CancellationToken cancellationToken)
    {
        JsonNode root = JsonNode.Parse("""
                                           {
                                             "components": {
                                               "schemas": {
                                                 "Account": {
                                                   "properties": {
                                                     "organization": { "type": "string", "format": "uuid" },
                                                     "warmup_pool_id": { "type": ["null", "string"], "format": "uuid4" },
                                                     "timestamp_created": { "type": "string", "format": "date-time" }
                                                   }
                                                 }
                                               }
                                             }
                                           }
                                           """)!;

        int changed = UuidFormatNormalizer.RemoveUuidFormats(root);

        await Assert.That(changed).IsEqualTo(2);
        await Assert.That(root["components"]!["schemas"]!["Account"]!["properties"]!["organization"]!["format"]).IsNull();
        await Assert.That(root["components"]!["schemas"]!["Account"]!["properties"]!["warmup_pool_id"]!["format"]).IsNull();
        await Assert.That(root["components"]!["schemas"]!["Account"]!["properties"]!["timestamp_created"]!["format"]!.GetValue<string>())
                    .IsEqualTo("date-time");
    }
}
