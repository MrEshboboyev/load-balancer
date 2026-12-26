// EN: Expose dashboard state and the session reset boundary.
// UZ: Panel holati va seansni yangilash yo'llarini taqdim etamiz.
using Relay.Observability;
using Relay.Traffic;

namespace Relay.Api;

internal static class SessionEndpoints
{
    // EN: Share the WebSocket snapshot shape and stop scheduled work before opening a new session.
    // UZ: WebSocket bilan bir xil shaklni beramiz va yangi seansdan avval rejalangan trafikni to'xtatamiz.
    public static void MapSession(this WebApplication app)
    {
        app.MapGet("/api/state", (DashboardState state) => Results.Json(state.Snapshot(), Journal.Json));
        app.MapPost("/api/session/reset", (TrafficControl traffic, Journal log) =>
        {
            if (traffic.Config.Running)
                traffic.Update(c => c with { Running = false });
            return Results.Ok(log.Reset());
        });
    }
}
