namespace Agience.Core;

/// <summary>
/// The process-status artifacts in one collection, and the requests that act on them.
/// </summary>
/// <remarks>
/// Only what the signed-in key can read is listed: a collection the key has no grant on answers
/// with an error, which the page shows as it is.
/// </remarks>
public sealed class ProcessSource(ArtifactClient client, string collectionId)
{
    private const string Json = "application/json";

    /// <summary>Every process-status artifact in the collection, by title.</summary>
    public async Task<IReadOnlyList<ProcessStatus>> ReadAsync(CancellationToken ct = default)
    {
        var found = new List<ProcessStatus>();
        foreach (var item in await client.ChildrenAsync(collectionId, Json, ct).ConfigureAwait(false))
        {
            if (ProcessStatus.KindOf(item) != ProcessStatus.Kind)
            {
                continue;
            }

            // A listing may leave the content out; read the artifact itself when it does.
            var status = ProcessStatus.From(item);
            if (status is null && item.TryGetProperty("id", out var id) && id.GetString() is { } sid)
            {
                status = ProcessStatus.From(await client.GetAsync(sid, ct).ConfigureAwait(false));
            }

            if (status is not null)
            {
                found.Add(status);
            }
        }

        return found.OrderBy(s => s.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Ask the status's supervisor to act on one of its processes.</summary>
    public async Task RequestAsync(ProcessStatus status, string process, ProcessAction action,
        CancellationToken ct = default)
    {
        var (context, content) = status.Request(process, action);
        await client.CreateAsync(collectionId, Json, ProcessStatus.RequestTitle, context, content, ct)
            .ConfigureAwait(false);
    }
}
