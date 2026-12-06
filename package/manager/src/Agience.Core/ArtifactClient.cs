using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Agience.Core;

/// <summary>A tool call that Agience answered with an error, or a reply that was not a tool result.</summary>
public sealed class ArtifactCallException(string message) : Exception(message);

/// <summary>
/// Reads and writes artifacts through an Agience MCP endpoint, signed in with an API key.
/// </summary>
/// <remarks>
/// <para>
/// Each call is one JSON-RPC <c>tools/call</c> with the key as a bearer token, and no
/// <c>initialize</c>: the endpoint is stateless, so each call stands alone. A tool result is text
/// holding JSON, and an error result raises <see cref="ArtifactCallException"/>.
/// </para>
/// <para>
/// The transport is a function so the rules — paging, the error result, the reply shape — are
/// tested without a network.
/// </para>
/// </remarks>
public sealed class ArtifactClient
{
    /// <summary>How many children one page asks for.</summary>
    public const int Page = 100;

    private readonly Func<string, CancellationToken, Task<string>> _post;
    private int _id;

    /// <summary>A client over HTTP: <paramref name="endpoint"/> is the MCP URL, <paramref name="key"/> the API key.</summary>
    public ArtifactClient(string endpoint, string key, HttpClient http)
        : this(async (body, ct) =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.Accept.ParseAdd("text/event-stream");
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new ArtifactCallException(
                    $"Agience answered {(int)response.StatusCode}" +
                    ((int)response.StatusCode == 401 ? ": the key was not accepted." : "."));
            }

            return text;
        })
    {
    }

    /// <summary>A client over any transport: <paramref name="post"/> sends one JSON-RPC body and returns the reply.</summary>
    public ArtifactClient(Func<string, CancellationToken, Task<string>> post) => _post = post;

    /// <summary>Call one tool; the result's JSON.</summary>
    public async Task<JsonNode?> CallAsync(string tool, JsonObject args, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = Interlocked.Increment(ref _id),
            ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = args },
        };
        var reply = await _post(body.ToJsonString(), ct).ConfigureAwait(false);

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(Unframe(reply));
        }
        catch (JsonException)
        {
            throw new ArtifactCallException($"{tool}: the reply was not JSON.");
        }

        if (root?["error"] is JsonObject error)
        {
            throw new ArtifactCallException($"{tool}: {error["message"]?.ToString() ?? "error"}");
        }

        var result = root?["result"] as JsonObject ?? new JsonObject();
        var text = string.Concat((result["content"] as JsonArray ?? new JsonArray())
            .OfType<JsonObject>().Select(c => c["text"]?.ToString() ?? ""));
        if (result["isError"]?.GetValueKind() == JsonValueKind.True)
        {
            throw new ArtifactCallException($"{tool}: {text}");
        }

        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return JsonValue.Create(text);
        }
    }

    /// <summary>The live children of a container with one content type, every page.</summary>
    public async Task<IReadOnlyList<JsonElement>> ChildrenAsync(
        string containerId, string contentType, CancellationToken ct = default)
    {
        var all = new List<JsonElement>();
        for (var offset = 0; ; )
        {
            var page = await CallAsync("get_children", new JsonObject
            {
                ["artifact_id"] = containerId,
                ["content_type"] = contentType,
                ["limit"] = Page,
                ["offset"] = offset,
            }, ct).ConfigureAwait(false);
            var items = page?["items"] as JsonArray;
            if (items is null || items.Count == 0)
            {
                return all;
            }

            foreach (var item in items.OfType<JsonObject>())
            {
                var state = item["state"]?.ToString() ?? "live";
                if (state == "live")
                {
                    all.Add(JsonDocument.Parse(item.ToJsonString()).RootElement.Clone());
                }
            }

            offset += items.Count;
            if (items.Count < Page)
            {
                return all;
            }
        }
    }

    /// <summary>One artifact, with its content.</summary>
    public async Task<JsonElement> GetAsync(string id, CancellationToken ct = default)
    {
        var item = await CallAsync("get_artifact", new JsonObject { ["artifact_id"] = id }, ct).ConfigureAwait(false);
        return JsonDocument.Parse(item?.ToJsonString() ?? "null").RootElement.Clone();
    }

    /// <summary>Create an artifact in a container; its id.</summary>
    public async Task<string?> CreateAsync(string containerId, string contentType, string name, string context,
        string content, CancellationToken ct = default)
    {
        var made = await CallAsync("create_artifact", new JsonObject
        {
            ["container_id"] = containerId,
            ["content_type"] = contentType,
            ["name"] = name,
            ["context"] = context,
            ["content"] = content,
        }, ct).ConfigureAwait(false);
        return made?["id"]?.ToString();
    }

    /// <summary>The JSON of a reply that may come as a server-sent event (<c>data: {...}</c>).</summary>
    private static string Unframe(string reply)
    {
        var trimmed = reply.TrimStart();
        if (trimmed.StartsWith('{'))
        {
            return trimmed;
        }

        var data = reply.Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Where(l => l.StartsWith("data:", StringComparison.Ordinal))
            .Select(l => l["data:".Length..].Trim());
        return string.Concat(data);
    }
}
