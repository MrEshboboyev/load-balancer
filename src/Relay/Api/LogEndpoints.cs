// EN: Serve the current dashboard window or the retained event history.
// UZ: Joriy panel seansi yoki saqlangan hodisalar tarixini beramiz.
using Relay.Observability;

namespace Relay.Api;

internal static class LogEndpoints
{
    // EN: Apply the same limit after filtering. Session kinds match exactly, historical searches ignore case.
    // UZ: Filtrdan keyin bir xil chegara qo'llanadi. Seansda nom aniq mos keladi, tarixda harf kattaligi farqlanmaydi.
    public static void MapLogs(this WebApplication app)
    {
        app.MapGet("/api/logs", (Journal log, string? requestId, string? kind, int? limit, string? journeyId, bool? session) =>
        {
            var count = Math.Clamp(limit ?? 150, 1, 2000);
            var entries = session == true
                ? log.SessionTail(2000).Where(e => (requestId == null || requestId == e.RequestId)
                    && (kind == null || e.Kind == kind) && (journeyId == null || e.JourneyId == journeyId))
                    .TakeLast(count).ToArray()
                : log.Read(requestId, kind, count, journeyId);
            return Results.Json(entries, Journal.Json);
        });
    }
}
