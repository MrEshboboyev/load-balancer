// EN: Orchestrate one downstream request across selection, forwarding, failover and delivery.
// UZ: Bitta mijoz so'rovi uchun tanlov, uzatish, qayta urinish va javobni boshqaramiz.
using Relay.Balancing;
using Relay.Domain;
using Relay.Observability;
using Relay.Traffic;
using System.Diagnostics;

namespace Relay.Proxy;

public sealed class ReverseProxyService(Pool pool, Journal log, CorrelatedHttpClient client,
    TrafficControl traffic, Metrics metrics, ProxyForwarder forwarder)
{
    // EN: One public request may require two upstream attempts but has a single final response.
    // UZ: Tashqi so'rov ikki urinishni talab qilishi mumkin, lekin yakuniy javobi bitta.
    public async Task Forward(HttpContext ctx)
    {
        var id = RequestIds.Get(ctx);
        var dispatch = client.Take(ctx);
        var journey = dispatch ?? new Journey(log, id);

        // EN: Only the HTTP edge is observable for external clients. The manual client logs its own send.
        // UZ: Tashqi mijozda faqat HTTP chegarasini ko'ramiz. Ichki mijoz jo'natishni o'zi yozadi.
        if (dispatch == null)
            journey.Hop("ClientSent", "http-edge", "client", detail: "External request observed at HTTP ingress");

        // EN: Snapshot policy once so a live configuration change affects only later requests.
        // UZ: Jonli sozlama o'zgarishi faqat keyingi so'rovlarga ta'sir qilishi uchun qoidani bir marta olamiz.
        var started = Stopwatch.GetTimestamp();
        var target = pool.Nodes.FirstOrDefault(n => n.Id == ctx.Request.Query["target"]);
        var route = new ProxyRequestContext(traffic.Config.Algorithm, ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            target, ctx.Request.Query["inject"] == "1", dispatch != null);

        // EN: Log receipt and policy before selection, even if no worker is available.
        // UZ: Ishchi topilmasa ham qabul va algoritmni tanlovdan oldin yozamiz.
        journey.Hop("ProxyReceived", "proxy", "proxy", detail: ctx.Request.Path);
        journey.Hop("AlgorithmSelected", "proxy", "proxy", algorithm: route.Algorithm,
            detail: target == null ? null : $"First attempt pinned to {target.Id}");

        metrics.Begin();
        var status = 503;
        Node? previous = null;
        byte[]? body = null;
        var delivered = false;
        try
        {
            for (var attempt = 1; attempt <= FailoverPolicy.MaxAttempts; attempt++)
            {
                // EN: Exclude the previous worker. An empty pool leaves the last failure or the initial 503.
                // UZ: Oldingi ishchini chiqaramiz. Tanlov bo'lmasa oxirgi xato yoki dastlabki 503 qoladi.
                var selection = pool.Acquire(route.Algorithm, route.ClientIp, previous, attempt == 1 ? route.Target : null);
                if (selection == null) break;
                previous = selection.Node;

                try
                {
                    (status, body) = await forwarder.SendAsync(ctx, route, journey, selection, attempt);
                }
                finally
                {
                    // EN: Release exactly once, including on timeout, disconnect and unexpected exceptions.
                    // UZ: Muddat tugasa, aloqa uzilsa yoki istisno bo'lsa ham bandlikni bir marta yechamiz.
                    pool.Release(previous);
                }

                // EN: Discard the failed body before switching workers. The client receives only the final result.
                // UZ: Ishchini almashtirishdan oldin xato javobini tashlaymiz. Mijoz faqat yakuniy natijani oladi.
                if (!FailoverPolicy.ShouldRetry(attempt, status, ctx.RequestAborted)) break;
                journey.Hop("RetryExcluded", "proxy", previous.Id, status, "Exclude failed worker", attempt: attempt);
                body = null;
            }

            // EN: Persist the final decision before writing any downstream bytes.
            // UZ: Mijozga biror bayt yozishdan oldin yakuniy qarorni qayd etamiz.
            journey.Hop("ProxyCompleted", "proxy", "proxy", status,
                previous == null ? "No eligible worker" : previous.Id, route.Algorithm, latency: Metrics.Elapsed(started));
            if (ctx.RequestAborted.IsCancellationRequested) return;

            await WriteResponse(ctx, id, previous, status, body);
            delivered = !ctx.RequestAborted.IsCancellationRequested;
        }
        finally
        {
            // EN: External completion confirms the server write only. The internal client confirms its own body read.
            // UZ: Tashqi so'rovda faqat server yozganini bilamiz. Ichki mijoz tanani o'qiganini o'zi tasdiqlaydi.
            metrics.End(status, Metrics.Elapsed(started));
            if (dispatch == null)
                journey.Hop(delivered ? "ClientReceived" : "ClientDisconnected", "http-edge", "client",
                    delivered ? status : 499, delivered
                        ? "Server finished the HTTP response. External client receipt is unconfirmed."
                        : "HTTP connection closed before completion");
        }
    }

    // EN: Pass through the selected worker's JSON or return a compact gateway error if no body arrived.
    // UZ: Ishchi JSON ini uzatamiz. Javob tanasi bo'lmasa, proksi qisqa xato qaytaradi.
    private static async Task WriteResponse(HttpContext ctx, string id, Node? node, int status, byte[]? body)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        if (node != null) ctx.Response.Headers["X-Backend"] = node.Id;
        if (body != null)
            await ctx.Response.Body.WriteAsync(body, ctx.RequestAborted);
        else
            await ctx.Response.WriteAsJsonAsync(new { requestId = id, status }, ctx.RequestAborted);
        await ctx.Response.CompleteAsync();
    }
}
