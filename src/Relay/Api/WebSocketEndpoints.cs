// EN: Upgrade the HTTP connection and delegate event delivery to the broadcaster.
// UZ: HTTP ulanishini WebSocket ga o'tkazib, hodisalarni uzatishni maxsus xizmatga beramiz.
using Relay.Observability;

namespace Relay.Api;

internal static class WebSocketEndpoints
{
    // EN: Reject plain HTTP. Keep the socket alive until streaming completes or the client disconnects.
    // UZ: Oddiy HTTP ni rad etamiz. Oqim tugaguncha yoki mijoz uzilguncha soketni ochiq saqlaymiz.
    public static void MapTelemetry(this WebApplication app)
    {
        app.MapGet("/api/events", async (HttpContext ctx, TelemetryBroadcaster stream) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = 400;
                return;
            }

            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            await stream.Stream(socket, ctx.RequestAborted);
        });
    }
}
