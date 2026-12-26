// EN: Handle direct health, work and failure requests on a worker.
// UZ: Ishchi portida tekshiruv, ish va xato so'rovlarini bajaramiz.
using Relay.Domain;
using Relay.Observability;
using Relay.Proxy;
using System.Diagnostics;

namespace Relay.Workers;

public sealed class WorkerEndpoints(Journal log, CorrelatedHttpClient client)
{
    // EN: Work errors do not affect health. The failure endpoint defaults to 100 percent.
    // UZ: Ishdagi sinov xatolari tekshiruvga ta'sir qilmaydi. Xato yo'li odatda 100 foiz xato beradi.
    public void Map(WebApplication host, Node node)
    {
        host.MapGet("/health", () => Results.Ok(new { node.Id }));
        host.MapGet("/work", (Func<HttpContext, Task<IResult>>)(ctx => Handle(ctx, node, 0)));
        host.MapGet("/fail", (HttpContext ctx, int? percent) => Handle(ctx, node, percent ?? 100));
    }

    // EN: Bound the delay and recover the proxy attempt number.
    // UZ: Kutish vaqtini cheklaymiz va proksi urinish raqamini olamiz.
    async Task<IResult> Handle(HttpContext ctx, Node node, int percent)
    {
        var id = RequestIds.Get(ctx);
        var delay = int.TryParse(ctx.Request.Query["delayMs"], out var ms) ? Math.Clamp(ms, 0, 10000) : 0;
        var started = Stopwatch.GetTimestamp();
        var journey = client.Take(ctx);
        var attempt = int.TryParse(ctx.Request.Headers["X-Relay-Attempt"], out var value) ? value : 1;
        try
        {
            // EN: Stop work when the proxy deadline closes the connection.
            // UZ: Proksi muddati tugab aloqa uzilsa ishni to'xtatamiz.
            await Task.Delay(delay, ctx.RequestAborted);
            var status = Random.Shared.Next(100) < percent ? 503 : 200;
            // EN: Direct calls get standalone logs. Proxied calls share the ordered result hop.
            // UZ: Bevosita chaqiruv alohida yoziladi. Proksi orqali kelgan natija safar tartibida yoziladi.
            if (journey == null)
                log.Write(new("WorkerResponded", "worker", id, node.Id, Status: status, LatencyMs: Metrics.Elapsed(started)));
            else
                journey.WorkerResult("worker", node, attempt, status, Metrics.Elapsed(started), ctx.Request.Path);
            // EN: Echo only allowed headers to keep the internal key private.
            // UZ: Ichki kalit oshkor bo'lmasligi uchun faqat ruxsat etilgan sarlavhalarni qaytaramiz.
            var headers = ctx.Request.Headers.Where(h => RequestHeaderMapper.AllowedHeader(h.Key))
                .ToDictionary(h => h.Key, h => h.Value.ToString());
            return Results.Json(new { requestId = id, node = node.Id, delayMs = delay, status, headers }, statusCode: status);
        }
        // EN: Log a direct cancellation here. The proxy classifies its own timeouts.
        // UZ: Bevosita bekor qilishni shu yerda yozamiz. Muddat tugaganini proksi aniqlaydi.
        catch (OperationCanceledException)
        {
            if (journey == null)
                log.Write(new("WorkerCanceled", "worker", id, node.Id, Status: 499, LatencyMs: Metrics.Elapsed(started)));
            throw;
        }
    }
}
