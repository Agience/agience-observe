using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Agience.Core;

/// <summary>What a person can ask a supervised process to do.</summary>
public enum ProcessAction
{
    Start,
    Stop,
    Restart,
}

/// <summary>One process a supervisor runs, as its status artifact reports it.</summary>
/// <param name="Held">Stopped on request, so the supervisor does not start it again by itself.</param>
public sealed record ProcessRow(
    string Name, bool Running, bool Held, int? Pid, DateTimeOffset? Started, int Restarts, int? LastExit);

/// <summary>
/// A process-status artifact read back: the supervisor's state and heartbeat, each process it runs,
/// and the last lines of its log.
/// </summary>
/// <remarks>
/// <para>
/// A supervisor writes one JSON artifact whose context kind is <c>process</c>. Its content is
/// <c>{"supervisor": {state, started, heartbeat}, "processes": [{name, running, held, pid, started,
/// restarts, last_exit}], "log": [...]}</c>. Nothing here knows which supervisor wrote it or what
/// its processes are: any artifact of that kind the person can read is listed.
/// </para>
/// <para>
/// A request to start, stop or restart one process is a second artifact, kind
/// <c>process-request</c>, in the same collection, naming the status artifact as its target
/// (<see cref="Request"/>). The supervisor acts on it, removes it and writes its status again, so
/// the change shows here at the next read.
/// </para>
/// </remarks>
public sealed record ProcessStatus(
    string Id,
    string Title,
    string State,
    DateTimeOffset? Started,
    DateTimeOffset? Heartbeat,
    IReadOnlyList<ProcessRow> Processes,
    IReadOnlyList<string> Log)
{
    /// <summary>The context kind of a status artifact.</summary>
    public const string Kind = "process";

    /// <summary>The context kind of a request artifact.</summary>
    public const string RequestKind = "process-request";

    /// <summary>The title a request artifact carries.</summary>
    public const string RequestTitle = "Process request";

    /// <summary>
    /// A heartbeat older than this reads as silent: the supervisor writes at least every five
    /// minutes, so two missed beats mean it is not running, whatever its last state said.
    /// </summary>
    public static readonly TimeSpan Silent = TimeSpan.FromMinutes(10);

    /// <summary>True when the supervisor has not written within <see cref="Silent"/>.</summary>
    public bool IsSilent(DateTimeOffset now) => Heartbeat is not { } beat || now - beat > Silent;

    /// <summary>The one word a row shows for a process.</summary>
    public string StateOf(ProcessRow row, DateTimeOffset now)
    {
        if (IsSilent(now))
        {
            return "Unknown";
        }

        if (row.Running)
        {
            return "Running";
        }

        return row.Held || State != "running" ? "Stopped" : "Restarting";
    }

    /// <summary>The kind in an artifact's context, which may arrive as an object or as a JSON string.</summary>
    public static string? KindOf(JsonElement item) => Text(Context(item)?["kind"]);

    /// <summary>The status from an artifact; null when it is not a process-status artifact or its content is unreadable.</summary>
    public static ProcessStatus? From(JsonElement item)
    {
        if (KindOf(item) != Kind)
        {
            return null;
        }

        var id = Str(item, "id");
        var content = Str(item, "content");
        if (id is null || content is null)
        {
            return null;
        }

        var title = Str(item, "name") ?? Text(Context(item)?["title"]) ?? id;
        return Parse(id, title, content);
    }

    /// <summary>The status from a status artifact's content; null when it is not JSON of that shape.</summary>
    public static ProcessStatus? Parse(string id, string title, string content)
    {
        JsonNode? doc;
        try
        {
            doc = JsonNode.Parse(content);
        }
        catch (JsonException)
        {
            return null;
        }

        if (doc is not JsonObject root || root["supervisor"] is not JsonObject sup)
        {
            return null;
        }

        var rows = new List<ProcessRow>();
        if (root["processes"] is JsonArray list)
        {
            foreach (var p in list.OfType<JsonObject>())
            {
                var name = Text(p["name"]);
                if (name is null)
                {
                    continue;
                }

                rows.Add(new ProcessRow(name, Flag(p["running"]), Flag(p["held"]), Number(p["pid"]),
                    Time(p["started"]), Number(p["restarts"]) ?? 0, Number(p["last_exit"])));
            }
        }

        var log = root["log"] is JsonArray lines
            ? lines.Select(Text).OfType<string>().ToList()
            : new List<string>();

        return new ProcessStatus(id, title, Text(sup["state"]) ?? "unknown", Time(sup["started"]),
            Time(sup["heartbeat"]), rows, log);
    }

    /// <summary>
    /// The request artifact that asks this status's supervisor to act on one process: its context
    /// and its content, both JSON.
    /// </summary>
    public (string Context, string Content) Request(string process, ProcessAction action)
    {
        var body = new JsonObject
        {
            ["title"] = RequestTitle,
            ["kind"] = RequestKind,
            ["target"] = Id,
            ["process"] = process,
            ["action"] = action.ToString().ToLowerInvariant(),
        };
        var text = body.ToJsonString();
        return (text, text);
    }

    private static JsonObject? Context(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("context", out var c))
        {
            return null;
        }

        try
        {
            return c.ValueKind switch
            {
                JsonValueKind.Object => JsonNode.Parse(c.GetRawText()) as JsonObject,
                JsonValueKind.String => JsonNode.Parse(c.GetString() ?? "") as JsonObject,
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Str(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var v)
            && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string? Text(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool Flag(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private static int? Number(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

    private static DateTimeOffset? Time(JsonNode? node) =>
        Text(node) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t : null;
}
