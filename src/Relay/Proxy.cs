using System.Diagnostics;

namespace Relay;

static class RequestIds
{
    public static bool Valid(string id) => id.Length is > 0 and <= 64 &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public static string Get(HttpContext ctx)
    {
        var id = ctx.Request.Headers["X-Request-Id"].ToString();
        if (!Valid(id)) id = Guid.NewGuid().ToString("N");
        ctx.Response.Headers["X-Request-Id"] = id;
        return id;
    }
}

public sealed class Proxy(Pool pool, Journal log, Journeys journeys, Traffic traffic, Metrics metrics, Settings settings)
{
    public async Task Forward(HttpContext ctx)
    {
        var id = RequestIds.Get(ctx);
        var dispatch = journeys.Take(ctx);
        var journey = dispatch ?? new Journey(log, id);
        if (dispatch == null)
            journey.Hop("ClientSent", "http-edge", "client", detail: "External request observed at HTTP ingress");
        var started = Stopwatch.GetTimestamp();
        var algorithm = traffic.Config.Algorithm;
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var target = pool.Nodes.FirstOrDefault(n => n.Id == ctx.Request.Query["target"]);
        journey.Hop("ProxyReceived", "proxy", "proxy", detail: ctx.Request.Path);
        journey.Hop("AlgorithmSelected", "proxy", "proxy", algorithm: algorithm,
            detail: target == null ? null : $"First attempt pinned to {target.Id}");
        metrics.Begin();
        var status = 503;
        Node? previous = null;
        byte[]? body = null;
        bool delivered = false;
        try
        {
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                var selection = pool.Acquire(algorithm, ip, previous, attempt == 1 ? target : null);
                if (selection == null) break;
                var node = selection.Node;
                previous = node;
                var path = attempt == 1 && ctx.Request.Query["inject"] == "1" ? "/fail" : ctx.Request.Path.Value;
                journey.Hop("ForwardingToWorker", "proxy", node.Id, detail: path, algorithm: algorithm,
                    attempt: attempt, connections: selection.Connections);
                var timer = Stopwatch.GetTimestamp();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
                timeout.CancelAfter(settings.TimeoutMs);
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, node.Url + path + ctx.Request.QueryString);
                    request.Headers.Add("X-Relay-Attempt", attempt.ToString());
                    foreach (var header in ctx.Request.Headers)
                        if (dispatch != null && Journeys.AllowedHeader(header.Key))
                            request.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
                    using var response = await journeys.Send(request, journey, timeout.Token);
                    status = (int)response.StatusCode;
                    // The lab workers only return small JSON documents. Read them before
                    // committing headers so the proxy hop precedes client delivery.
                    body = await response.Content.ReadAsByteArrayAsync(timeout.Token);
                }
                catch (OperationCanceledException) { status = ctx.RequestAborted.IsCancellationRequested ? 499 : 504; }
                catch (Exception e) when (e is HttpRequestException or IOException) { status = 502; }
                finally
                {
                    pool.Release(node);
                    journey.WorkerResult("proxy", node, attempt, status, Metrics.Elapsed(timer),
                        status == 504 ? "Upstream timeout" : "Upstream HTTP result");
                }
                if (status < 500 || attempt == 2 || ctx.RequestAborted.IsCancellationRequested) break;
                journey.Hop("RetryExcluded", "proxy", node.Id, status, "Exclude failed worker", attempt: attempt);
                body = null;
            }
            journey.Hop("ProxyCompleted", "proxy", "proxy", status,
                previous == null ? "No eligible worker" : previous.Id, algorithm, latency: Metrics.Elapsed(started));
            if (ctx.RequestAborted.IsCancellationRequested) return;
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json";
            if (previous != null) ctx.Response.Headers["X-Backend"] = previous.Id;
            if (body != null) await ctx.Response.Body.WriteAsync(body, ctx.RequestAborted);
            else await ctx.Response.WriteAsJsonAsync(new { requestId = id, status }, ctx.RequestAborted);
            await ctx.Response.CompleteAsync();
            delivered = !ctx.RequestAborted.IsCancellationRequested;
        }
        finally
        {
            metrics.End(status, Metrics.Elapsed(started));
            if (dispatch == null)
                journey.Hop(delivered ? "ClientReceived" : "ClientDisconnected", "http-edge", "client",
                    delivered ? status : 499, delivered
                        ? "Server finished the HTTP response. External client receipt is unconfirmed."
                        : "HTTP connection closed before completion");
        }
    }
}
