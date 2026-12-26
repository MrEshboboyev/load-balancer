// EN: Translate dashboard commands into traffic, listener and drain operations.
// UZ: Panel buyruqlarini trafik, port va qabulni boshqarish amallariga aylantiramiz.
using Relay.Balancing;
using Relay.Domain;
using Relay.Observability;
using Relay.Traffic;
using Relay.Workers;

namespace Relay.Api;

internal static class ControlEndpoints
{
    // EN: Map explicit controls. Changing a rate or algorithm never starts the generator.
    // UZ: Buyruqlarni yo'llarga bog'laymiz. Tezlik yoki algoritmni almashtirish generatorni yoqmaydi.
    public static void MapControls(this WebApplication app)
    {
        app.MapPost("/api/traffic/config", (Change change, TrafficControl traffic) =>
            change.IsValid ? Results.Ok(traffic.Update(change.Apply)) : Results.BadRequest());
        app.MapPost("/api/traffic/start", (TrafficControl traffic) => traffic.Update(c => c with { Running = true }));
        app.MapPost("/api/traffic/stop", (TrafficControl traffic) => traffic.Update(c => c with { Running = false }));
        app.MapPost("/api/traffic/burst", Burst);
        app.MapPost("/api/nodes/{id}/{action}", ControlNode);
    }

    // EN: Validate batch size, timing and the eight-digit hex prefix before sending concurrent calls.
    // UZ: Parallel yuborishdan oldin guruh hajmi, vaqt va sakkiz xonali o'n oltilik prefiksni tekshiramiz.
    private static async Task<IResult> Burst(TrafficGenerator traffic, int? count, int? delayMs,
        bool? failOnce, string? batchId, CancellationToken token)
    {
        if (count is < 1 or > 100 || delayMs is < 0 or > 5000 ||
            batchId != null && (batchId.Length != 8 || !batchId.All(char.IsAsciiHexDigit)))
            return Results.BadRequest();

        await traffic.Burst(count ?? 10, token, delayMs, failOnce, batchId);
        return Results.Ok();
    }

    // EN: A kill stops Kestrel. A drain changes routing while leaving the port and existing work alone.
    // UZ: Kill Kestrel ni to'xtatadi. Drain esa port va davom etayotgan ishlarga tegmay yo'naltirishni o'zgartiradi.
    private static async Task<IResult> ControlNode(string id, string action, Pool pool,
        WorkerHostManager workers, Journal log, CancellationToken token)
    {
        var node = pool.Nodes.SingleOrDefault(n => n.Id == id);
        if (node == null) return Results.NotFound();

        switch (action)
        {
            case "kill":
            case "revive":
                await workers.SetRunning(node, action == "revive", token);
                break;
            case "drain":
            case "resume":
                pool.Drain(node, action == "drain");
                // EN: Record operator intent separately from probe-driven health changes.
                // UZ: Operator buyrug'ini tekshiruv natijasidagi o'zgarishdan alohida yozamiz.
                log.Write(new(action == "drain" ? "Draining" : "Resumed", "control", Node: id));
                break;
            default:
                return Results.BadRequest();
        }
        return Results.Ok();
    }
}
