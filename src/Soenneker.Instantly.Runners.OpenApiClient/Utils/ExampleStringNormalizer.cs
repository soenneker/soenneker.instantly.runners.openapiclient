using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Soenneker.Extensions.Task;
using Soenneker.Utils.File.Abstract;
using Soenneker.Instantly.Runners.OpenApiClient.Utils.Abstract;

namespace Soenneker.Instantly.Runners.OpenApiClient.Utils;

/// <inheritdoc cref="IExampleStringNormalizer"/>
public sealed class ExampleStringNormalizer : IExampleStringNormalizer
{
    private readonly IFileUtil _fileUtil;
    private readonly List<(Func<string, bool> match, string replacement)> _rules = [];

         private static readonly Regex CommaGuidListRegex =
        new(@"^\s*(?:[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\s*(?:,\s*[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\s*)+$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public ExampleStringNormalizer(IFileUtil fileUtil) => _fileUtil = fileUtil;

    /// <summary>
    /// Adds rule.
    /// </summary>
    /// <param name="matcher">The matcher.</param>
    /// <param name="replacement">The replacement.</param>
    /// <returns>The result of the operation.</returns>
    public ExampleStringNormalizer AddRule(Func<string, bool> matcher, string replacement)
    {
        _rules.Add((matcher, replacement));
        return this;
    }


    /// <summary>
    /// Executes the normalize operation.
    /// </summary>
    /// <param name="jsonPath">The json path.</param>
    /// <param name="ct">The ct.</param>
    /// <returns>A task containing the result of the operation.</returns>
    public ValueTask<int> Normalize(string jsonPath, CancellationToken ct = default) => Normalize(jsonPath, ct, removeUuidFormats: false);

    internal async ValueTask<int> Normalize(string jsonPath, CancellationToken ct, bool removeUuidFormats)
    {
        string json = await _fileUtil.Read(jsonPath, cancellationToken: ct).NoSync();
        JsonNode root = JsonNode.Parse(json)!;

        int changed = Traverse(root, key: null, parentKey: null, inExample: false, index: -1);
        if (removeUuidFormats)
            changed += UuidFormatNormalizer.RemoveUuidFormats(root);

        await _fileUtil.Write(jsonPath, root.ToJsonString(new JsonSerializerOptions {WriteIndented = true}), cancellationToken: ct).NoSync();

        return changed;
    }

    private int Traverse(JsonNode? node, string? key, string? parentKey, bool inExample, int index)
    {
        // promote context when we hit an example marker
        bool hereIsExample = key is not null && (
            /* "example": "…" */
            key.Equals("example", StringComparison.OrdinalIgnoreCase) ||
            /*  "examples": [ "…" ]   OR   "examples": { "foo": { "value": "…" } }  */
            key.Equals("examples", StringComparison.OrdinalIgnoreCase) ||
            /* inner { "value": "…" } of a named examples block */
            key.Equals("value", StringComparison.OrdinalIgnoreCase) && parentKey?.Equals("examples", StringComparison.OrdinalIgnoreCase) == true);

        bool ctx = inExample || hereIsExample;
        int hits = 0;

        switch (node)
        {
            /* ----- object ----- */
            case JsonObject obj:
                for (int i = 0; i < obj.Count; i++)
                {
                    KeyValuePair<string, JsonNode?> kv = obj.GetAt(i);
                    hits += Traverse(kv.Value, kv.Key, key, ctx, i);
                }
                break;

            /* ----- array ------ */
            case JsonArray arr:
                for (int i = 0; i < arr.Count; i++) // index‑based
                    hits += Traverse(arr[i], key, parentKey, ctx, i);
                break;

            /* ----- leaf value in example context ----- */
            case JsonValue val when ctx && val.TryGetValue<string>(out string? s):
                s = s!.Trim();

                /* ➊ comma‑separated list of GUIDs? */
                if (s.Contains(',') && CommaGuidListRegex.IsMatch(s))
                {
                    int cnt = s.AsSpan().Count(',') + 1;
                    const string guid = FileOperationsUtil.ExampleGuid;
                    string joined = string.Create(checked(cnt * (guid.Length + 1) - 1), cnt, static (buffer, count) =>
                    {
                        for (int i = 0; i < count; i++)
                        {
                            if (i != 0)
                            {
                                buffer[0] = ',';
                                buffer = buffer[1..];
                            }
                            guid.CopyTo(buffer);
                            buffer = buffer[guid.Length..];
                        }
                    });

                    ReplaceValue(val, index, JsonValue.Create(joined)!);
                    hits += cnt;
                    break;                          // done with this value
                }

                /* ➋ let the existing rule list handle single GUID, ObjectId, ptid … */
                foreach ((Func<string, bool> match, string repl) in _rules)
                {
                    if (match(s))
                    {
                        ReplaceValue(val, index, JsonValue.Create(repl)!);
                        hits++;
                        break;
                    }
                }
                break;
        }

        return hits;
    }

    private static void ReplaceValue(JsonNode node, int index, JsonNode replacement)
    {
        if (node.Parent is JsonArray array)
            array[index] = replacement;
        else if (node.Parent is JsonObject obj)
            obj.SetAt(index, replacement);
    }
}
