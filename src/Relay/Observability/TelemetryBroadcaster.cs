// EN: One sender per WebSocket carries live telemetry and replies to disk-backed replay requests.
// UZ: Har WebSocket uchun bitta yuboruvchi jonli ma'lumot va fayldan olingan takroriy yozuvlarni uzatadi.
using Relay.Domain;
using Relay.Proxy;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace Relay.Observability;

public sealed class TelemetryBroadcaster(Journal journal, DashboardState dashboard)
{
    // EN: The ticket pairs replies with UI selections. JourneyId separates repeated request IDs.
    // UZ: Ticket javobni paneldagi tanlovga bog'laydi. JourneyId takrorlangan so'rov ID larini ajratadi.
    record ReplayRequest(string Type, int Ticket, string RequestId, string JourneyId);
    record ReplayResult(int Ticket, Entry[] Hops);

    // EN: Follow only events after connection and link both loops to the HTTP cancellation token.
    // UZ: Ulanishdan keyingi hodisalarni kuzatamiz va ikki siklni HTTP bekor qilish signaliga bog'laymiz.
    public async Task Stream(WebSocket socket, CancellationToken token)
    {
        var cursor = journal.Cursor;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        // EN: A single queued reply limits memory. Only this loop writes to the socket.
        // UZ: Navbatdagi bitta javob xotirani cheklaydi. Soketga faqat shu sikl yozadi.
        var replies = Channel.CreateBounded<ReplayResult>(1);
        var closed = Receive(socket, replies.Writer, stop);
        try
        {
            // EN: Check every 50 ms and refresh idle dashboards at least every 500 ms.
            // UZ: Har 50 ms da tekshiramiz, tinch panelni ham har 500 ms da yangilaymiz.
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
            var last = 0L;
            do
            {
                replies.Reader.TryRead(out var replay);
                if (replay == null && cursor == journal.Cursor && Environment.TickCount64 - last < 500)
                    continue;

                var (events, gap) = journal.ReadSince(ref cursor);
                // EN: Keep the exact frame shape. No journal lock is held during network I/O.
                // UZ: Kadr tuzilishini saqlaymiz. Tarmoqqa yuborishda jurnal qulfi bo'sh.
                var payload = JsonSerializer.SerializeToUtf8Bytes(new { events, state = dashboard.Snapshot(), gap, replay }, Journal.Json);
                await socket.SendAsync(payload, WebSocketMessageType.Text, true, stop.Token);
                last = Environment.TickCount64;
            } while (await timer.WaitForNextTickAsync(stop.Token));
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            // EN: Stop the receiver before acknowledging a remote close.
            // UZ: Ulanish yopilishini tasdiqlashdan oldin qabul qilishni to'xtatamiz.
            await stop.CancelAsync();
            await closed;
            if (socket.State == WebSocketState.CloseReceived)
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
        }
    }

    // EN: Reassemble bounded text frames independently of the live sender.
    // UZ: Cheklangan matn bo'laklarini jonli yuboruvchidan mustaqil yig'amiz.
    async Task Receive(WebSocket socket, ChannelWriter<ReplayResult> replies, CancellationTokenSource stop)
    {
        try
        {
            var buffer = new byte[1024];
            while (!stop.IsCancellationRequested)
            {
                var length = 0;
                ValueWebSocketReceiveResult part;
                do
                {
                    // EN: Reject oversized or non-text requests without growing the buffer.
                    // UZ: Buferni kattalashtirmasdan hajmi oshgan yoki matn bo'lmagan so'rovni rad etamiz.
                    if (length == buffer.Length) return;
                    part = await socket.ReceiveAsync(buffer.AsMemory(length), stop.Token);
                    if (part.MessageType != WebSocketMessageType.Text) return;
                    length += part.Count;
                } while (!part.EndOfMessage);

                // EN: Require both identifiers. Replay only reads logs and never dispatches HTTP.
                // UZ: Ikkala identifikatorni ham tekshiramiz. Takroriy ko'rish faqat jurnalni o'qiydi, HTTP so'rovi yubormaydi.
                var query = JsonSerializer.Deserialize<ReplayRequest>(buffer.AsSpan(0, length), Journal.Json);
                if (query is not { Type: "replay", RequestId: not null } || !RequestIds.Valid(query.RequestId)
                    || !Guid.TryParseExact(query.JourneyId, "N", out _)) continue;
                var hops = journal.Read(query.RequestId, null, 2000, query.JourneyId);
                await replies.WriteAsync(new(query.Ticket, hops), stop.Token);
            }
        }
        catch (JsonException) { }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        // EN: A closed or invalid receive stream also stops the sender.
        // UZ: Qabul oqimi yopilsa yoki buzilsa, yuboruvchi ham to'xtaydi.
        finally { await stop.CancelAsync(); }
    }
}
