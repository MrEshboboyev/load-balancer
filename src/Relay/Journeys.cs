using System.Collections.Concurrent;
using System.Diagnostics;

namespace Relay;

public record Dispatch(string? RequestId = null, int DelayMs = 250, bool FailOnce = false,
    string? Target = null, Dictionary<string, string>? Headers = null);

public sealed class Journey(Journal log, string requestId)
{
    readonly long started = Stopwatch.GetTimestamp();
    readonly object gate = new();
    int hopIndex;
    int recordedAttempt;
    string? session;
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string RequestId => requestId;

    public Entry Hop(string kind, string source, string node, int status = 0, string? detail = null,
        Algorithm? algorithm = null, int? attempt = null, Dictionary<string, int>? connections = null,
        double? latency = null)
    {
        lock (gate)
        {
            var elapsed = Metrics.Elapsed(started);
            var entry = log.Write(new Entry(kind, source, requestId, node, algorithm?.ToString(),
                status, latency ?? elapsed, detail, connections, attempt) {
                JourneyId = Id, SessionId = session, HopIndex = ++hopIndex, ElapsedMs = elapsed
            });
            session = entry.SessionId;
            return entry;
        }
    }

    // The worker normally owns this hop. The proxy can observe a transport error
    // before a worker ever receives the request, or while a delayed worker cancels.
    public void WorkerResult(string source, Node node, int attempt, int status, double latency, string detail)
    {
        lock (gate)
        {
            if (recordedAttempt >= attempt) return;
            recordedAttempt = attempt;
            Hop(status >= 400 ? "WorkerFailed" : "WorkerResponded", source, node.Id, status,
                detail, attempt: attempt, latency: latency);
        }
    }
}

public sealed class Journeys(Journal log, HttpClient client, Settings settings, Pool pool)
{
    // Internal correlation is single-use. A caller reusing a public request ID
    // must not join a concurrent journey or mix its replay with another run.
    readonly ConcurrentDictionary<string, Journey> pending = new();
    public const string Token = "X-Relay-Dispatch";

    public Journey? Take(HttpContext ctx) =>
        pending.TryRemove(ctx.Request.Headers[Token].ToString(), out var journey) ? journey : null;

    public async Task<HttpResponseMessage> Send(HttpRequestMessage request, Journey journey,
        CancellationToken token)
    {
        var key = Guid.NewGuid().ToString("N");
        pending[key] = journey;
        try
        {
            request.Headers.Add(Token, key);
            request.Headers.Add("X-Request-Id", journey.RequestId);
            return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        }
        finally { pending.TryRemove(key, out _); }
    }

    public static bool AllowedHeader(string key) =>
        key.StartsWith("X-", StringComparison.OrdinalIgnoreCase) &&
        !key.StartsWith("X-Relay-", StringComparison.OrdinalIgnoreCase) &&
        !key.Equals("X-Request-Id", StringComparison.OrdinalIgnoreCase) &&
        key.Length is > 2 and <= 64 && key.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    public async Task<IResult> DispatchOne(Dispatch options, HttpContext ctx)
    {
        var id = options.RequestId ?? ctx.Request.Headers["X-Request-Id"].FirstOrDefault()
            ?? Guid.NewGuid().ToString("N");
        if (!RequestIds.Valid(id) || options.DelayMs is < 0 or > 5000 ||
            (options.Target != null && !pool.Nodes.Any(n => n.Id == options.Target)))
            return Results.BadRequest("Check request ID, delay (0–5000 ms) and target.");
        var url = $"{settings.Url}/work?delayMs={options.DelayMs}&inject={(options.FailOnce ? 1 : 0)}";
        if (options.Target != null) url += "&target=" + options.Target;
        using var message = new HttpRequestMessage(HttpMethod.Get, url);
        if (options.Headers?.Count > 16) return Results.BadRequest("At most 16 custom headers.");
        foreach (var (key, value) in options.Headers ?? [])
        {
            if (!AllowedHeader(key) || value == null || value.Length > 512 || value.Any(c => c < 32 || c > 126))
                return Results.BadRequest("Use printable ASCII values and custom X- headers. X-Relay-* and X-Request-Id are reserved.");
            message.Headers.Add(key, value);
        }
        var journey = new Journey(log, id);
        var first = journey.Hop("ClientSent", "client", "client", detail: message.RequestUri!.PathAndQuery);
        try
        {
            using var response = await Send(message, journey, ctx.RequestAborted);
            var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(ctx.RequestAborted);
            var status = (int)response.StatusCode;
            var last = journey.Hop("ClientReceived", "client", "client", status, "HTTP response body read");
            ctx.Response.Headers["X-Request-Id"] = id;
            return Results.Ok(new { requestId = id, journeyId = journey.Id, status,
                startSeq = first.Seq, endSeq = last.Seq, response = body });
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or System.Text.Json.JsonException)
        {
            journey.Hop("ClientDisconnected", "client", "client", ctx.RequestAborted.IsCancellationRequested ? 499 : 502);
            return Results.StatusCode(502);
        }
    }
}
