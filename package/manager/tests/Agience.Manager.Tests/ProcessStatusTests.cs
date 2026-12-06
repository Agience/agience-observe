using System.Text.Json;
using System.Text.Json.Nodes;
using Agience.Core;
using Xunit;

namespace Agience.Manager.Tests;

/// <summary>
/// The process-status artifact read back, the request written for it, and the client's reply rules.
/// </summary>
public class ProcessStatusTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 23, 0, 0, TimeSpan.Zero);

    private const string Content = """
        {
          "supervisor": {"state": "running", "pid": 10, "started": "2026-12-01T20:00:00Z",
                         "heartbeat": "2026-12-01T22:58:00Z"},
          "processes": [
            {"name": "watch", "running": true, "pid": 11, "started": "2026-12-01T20:00:05Z",
             "restarts": 2, "last_exit": 1},
            {"name": "idle", "running": false, "held": true, "pid": null, "started": null,
             "restarts": 0, "last_exit": 0},
            {"name": "gap", "running": false, "pid": null, "started": "2026-12-01T21:00:00Z",
             "restarts": 1, "last_exit": 3}
          ],
          "log": ["one", "two"]
        }
        """;

    private static JsonElement Item(string kind, string? content = Content, bool contextAsString = true)
    {
        var context = new JsonObject { ["title"] = "Process status: here", ["kind"] = kind };
        var item = new JsonObject
        {
            ["id"] = "s-1",
            ["context"] = contextAsString ? context.ToJsonString() : context,
        };
        if (content is not null)
        {
            item["content"] = content;
        }

        return JsonDocument.Parse(item.ToJsonString()).RootElement.Clone();
    }

    [Fact]
    public void A_status_artifact_reads_back_every_process_its_heartbeat_and_its_log()
    {
        var status = ProcessStatus.From(Item("process"))!;

        Assert.Equal("s-1", status.Id);
        Assert.Equal("Process status: here", status.Title);
        Assert.Equal("running", status.State);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 22, 58, 0, TimeSpan.Zero), status.Heartbeat);
        Assert.Equal(new[] { "watch", "idle", "gap" }, status.Processes.Select(p => p.Name));
        Assert.Equal(2, status.Processes[0].Restarts);
        Assert.Equal(1, status.Processes[0].LastExit);
        Assert.Null(status.Processes[1].Pid);
        Assert.Equal(new[] { "one", "two" }, status.Log);
    }

    [Fact]
    public void The_context_reads_the_same_as_an_object_or_as_a_string()
    {
        Assert.NotNull(ProcessStatus.From(Item("process", contextAsString: false)));
        Assert.NotNull(ProcessStatus.From(Item("process", contextAsString: true)));
    }

    [Fact]
    public void An_artifact_of_another_kind_or_with_no_content_is_not_a_status()
    {
        Assert.Null(ProcessStatus.From(Item("ticket")));
        Assert.Null(ProcessStatus.From(Item("process", content: null)));
        Assert.Null(ProcessStatus.From(Item("process", content: "not json")));
        Assert.Null(ProcessStatus.From(Item("process", content: "{\"processes\": []}")));
    }

    [Fact]
    public void A_stopped_on_request_process_reads_stopped_and_an_exited_one_reads_restarting()
    {
        // The supervisor starts an exited child again by itself unless a request held it: the two
        // look alike in "running": false, and only the held flag tells a person which to expect.
        var status = ProcessStatus.From(Item("process"))!;

        Assert.Equal("Running", status.StateOf(status.Processes[0], Now));
        Assert.Equal("Stopped", status.StateOf(status.Processes[1], Now));
        Assert.Equal("Restarting", status.StateOf(status.Processes[2], Now));
    }

    [Fact]
    public void A_silent_supervisor_shows_no_process_as_running()
    {
        // Its last word was "running", but a supervisor that stopped writing may be gone with its
        // children: reading that word back would paint a dead process as live.
        var status = ProcessStatus.From(Item("process"))!;
        var later = Now + ProcessStatus.Silent + TimeSpan.FromMinutes(1);

        Assert.True(status.IsSilent(later));
        Assert.All(status.Processes, p => Assert.Equal("Unknown", status.StateOf(p, later)));
    }

    [Fact]
    public void A_request_names_its_target_process_and_action()
    {
        var status = ProcessStatus.From(Item("process"))!;

        var (context, content) = status.Request("watch", ProcessAction.Restart);
        var doc = JsonNode.Parse(context)!;

        Assert.Equal(context, content);
        Assert.Equal("process-request", doc["kind"]!.ToString());
        Assert.Equal("Process request", doc["title"]!.ToString());
        Assert.Equal("s-1", doc["target"]!.ToString());
        Assert.Equal("watch", doc["process"]!.ToString());
        Assert.Equal("restart", doc["action"]!.ToString());
    }

    private static string Reply(JsonNode? result, bool isError = false) => new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["id"] = 1,
        ["result"] = new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject
            {
                ["type"] = "text",
                ["text"] = result?.ToJsonString() ?? "",
            }),
            ["isError"] = isError,
        },
    }.ToJsonString();

    [Fact]
    public async Task The_source_lists_only_process_artifacts_reading_content_a_listing_left_out()
    {
        var sent = new List<JsonNode>();
        var other = new JsonObject { ["id"] = "t-1", ["context"] = "{\"kind\": \"ticket\"}", ["content"] = "{}" };
        var bare = new JsonObject { ["id"] = "s-1", ["context"] = "{\"kind\": \"process\", \"title\": \"Process status: here\"}" };
        var full = bare.DeepClone().AsObject();
        full["content"] = Content;

        var client = new ArtifactClient((body, _) =>
        {
            var call = JsonNode.Parse(body)!;
            sent.Add(call);
            var tool = call["params"]!["name"]!.ToString();
            return Task.FromResult(tool switch
            {
                "get_children" => Reply(new JsonObject { ["items"] = new JsonArray(other.DeepClone(), bare.DeepClone()) }),
                "get_artifact" => Reply(full),
                _ => Reply(new JsonObject { ["id"] = "r-1" }),
            });
        });

        var source = new ProcessSource(client, "c-1");
        var statuses = await source.ReadAsync();

        var status = Assert.Single(statuses);
        Assert.Equal(3, status.Processes.Count);
        Assert.Equal("c-1", sent[0]["params"]!["arguments"]!["artifact_id"]!.ToString());
        Assert.Equal("application/json", sent[0]["params"]!["arguments"]!["content_type"]!.ToString());

        await source.RequestAsync(status, "watch", ProcessAction.Stop);
        var create = sent.Last()["params"]!;
        Assert.Equal("create_artifact", create["name"]!.ToString());
        Assert.Equal("c-1", create["arguments"]!["container_id"]!.ToString());
        Assert.Equal("stop", JsonNode.Parse(create["arguments"]!["context"]!.ToString())!["action"]!.ToString());
    }

    [Fact]
    public async Task A_tool_error_is_raised_not_read_as_an_empty_collection()
    {
        // An empty list for a key with no grant would read as "nothing to supervise", when the
        // truth is "you cannot see it".
        var client = new ArtifactClient((_, _) => Task.FromResult(Reply(JsonValue.Create("not permitted"), isError: true)));

        var ex = await Assert.ThrowsAsync<ArtifactCallException>(() => new ProcessSource(client, "c-1").ReadAsync());
        Assert.Contains("not permitted", ex.Message);
    }

    [Fact]
    public async Task A_reply_framed_as_a_server_sent_event_reads_the_same()
    {
        var client = new ArtifactClient((_, _) =>
            Task.FromResult("event: message\r\ndata: " + Reply(new JsonObject { ["items"] = new JsonArray() }) + "\r\n\r\n"));

        Assert.Empty(await client.ChildrenAsync("c-1", "application/json"));
    }

    [Fact]
    public void A_saved_key_is_never_stored_as_typed()
    {
        var path = Path.Combine(Path.GetTempPath(), "agience-processes-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var settings = new ProcessSettings { Endpoint = "https://m.example/mcp", Collection = "c-1" };
            settings.SetKey("secret-key", b => b.Reverse().ToArray());
            settings.Save(path);

            Assert.DoesNotContain("secret-key", File.ReadAllText(path));
            var back = ProcessSettings.Load(path);
            Assert.True(back.Complete);
            Assert.Equal("secret-key", back.Key(b => b.Reverse().ToArray()));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
