// EN: Perform exactly one HTTP attempt. The reverse proxy owns selection and retry decisions.
// UZ: Bitta HTTP urinishini bajaramiz. Ishchi tanlash va qayta urinishni proksi hal qiladi.
using Relay.Domain;
using Relay.Hosting;
using Relay.Observability;
using System.Diagnostics;

namespace Relay.Proxy;

public sealed class ProxyForwarder(CorrelatedHttpClient client, Settings settings)
{
    // EN: Return the upstream status and small JSON body without committing the downstream response.
    // UZ: Mijozga javobni boshlamasdan ishchi kodi va kichik JSON tanasini qaytaramiz.
    public async Task<(int Status, byte[]? Body)> SendAsync(HttpContext ctx, ProxyRequestContext route,
        Journey journey, Selection selection, int attempt)
    {
        var node = selection.Node;
        var path = attempt == 1 && route.FailOnce ? "/fail" : ctx.Request.Path.Value;

        // EN: Record the chosen worker and the active counts captured at reservation time.
        // UZ: Tanlangan ishchi va tanlov paytidagi faol ulanishlar sonini yozamiz.
        journey.Hop("ForwardingToWorker", "proxy", node.Id, detail: path, algorithm: route.Algorithm,
            attempt: attempt, connections: selection.Connections);

        // EN: Each attempt gets its own deadline and also observes client cancellation.
        // UZ: Har bir urinishning o'z muddati bor. Mijoz bekor qilsa ham urinish to'xtaydi.
        var timer = Stopwatch.GetTimestamp();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        timeout.CancelAfter(settings.TimeoutMs);
        var status = 502;
        byte[]? body = null;
        try
        {
            // EN: Preserve the original query and attach only approved headers to a fresh GET.
            // UZ: Yangi GET so'rovida asl so'rov parametrlarini saqlaymiz va faqat ruxsat etilgan sarlavhalarni qo'shamiz.
            using var request = new HttpRequestMessage(HttpMethod.Get, node.Url + path + ctx.Request.QueryString);
            RequestHeaderMapper.Map(ctx.Request, request, attempt, route.Manual);

            // EN: Keep the same timeout through the body read so a stalled worker cannot hold a slot.
            // UZ: Ishchi ulanishni band qilib qolmasligi uchun javob tanasini ham shu muddat bilan o'qiymiz.
            using var response = await client.Send(request, journey, timeout.Token);
            status = (int)response.StatusCode;
            body = await response.Content.ReadAsByteArrayAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            // EN: Distinguish a disconnected client from an upstream timeout.
            // UZ: Mijoz uzilishini ishchi javobi kechikishidan ajratamiz.
            status = ctx.RequestAborted.IsCancellationRequested ? 499 : 504;
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            // EN: A refused connection or broken response is a bad gateway result.
            // UZ: Ulanish rad etilsa yoki javob uzilsa, proksi 502 kodini beradi.
            status = 502;
        }
        finally
        {
            // EN: Supply a fallback observation if the worker could not log its own result.
            // UZ: Ishchi natijani yozolmasa, proksi kuzatgan natijani qayd etamiz.
            journey.WorkerResult("proxy", node, attempt, status, Metrics.Elapsed(timer),
                status == 504 ? "Upstream timeout" : "Upstream HTTP result");
        }
        return (status, body);
    }
}
