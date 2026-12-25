using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Serilog;
using Serilog.Events;

namespace Relay;

public record Entry(string Kind, string Source, string? RequestId = null, string? Node = null,
    string? Algorithm = null, int? Status = null, double? LatencyMs = null, string? Detail = null,
    Dictionary<string, int>? Connections = null, int? Attempt = null)
{
    public DateTimeOffset Time { get; init; }
    public long Seq { get; init; }
    public string? JourneyId { get; init; }
    public string? SessionId { get; init; }
    public int? HopIndex { get; init; }
    public double? ElapsedMs { get; init; }
    // Attached after serialization so the browser can show the exact persisted bytes as text.
    public string? RawLine { get; init; }
}

public sealed class Journal : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };
    readonly Queue<Entry> recent = new();
    readonly string directory;
    readonly Serilog.Core.Logger logger;
    long sequence;
    long sessionStartSeq, totalJourneys, activeJourneys, retries;
    string sessionId = Guid.NewGuid().ToString("N");
    readonly Queue<Entry> session = new();

    public Journal(string directory, bool console = true, bool verboseProbes = false)
    {
        this.directory = directory;
        const string template = "{Message:lj}{NewLine}";
        var config = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.File(Path.Combine(directory, "lb-.json"),
            outputTemplate: template, rollingInterval: RollingInterval.Day,
            rollOnFileSizeLimit: true, fileSizeLimitBytes: 4_194_304, retainedFileCountLimit: 8);
        if (console) config.WriteTo.Console(outputTemplate: template,
            restrictedToMinimumLevel: verboseProbes ? LogEventLevel.Debug : LogEventLevel.Information);
        logger = config.CreateLogger();
    }

    public object Session()
    {
        lock (recent) return new { sessionId, sessionStartSeq, totalJourneys, activeJourneys, retries };
    }

    public object Reset()
    {
        lock (recent)
        {
            sessionId = Guid.NewGuid().ToString("N");
            sessionStartSeq = sequence;
            totalJourneys = activeJourneys = retries = 0;
            session.Clear();
            return Session();
        }
    }

    public Entry[] SessionTail(int limit)
    {
        lock (recent) return session.TakeLast(Math.Clamp(limit, 1, 2000)).ToArray();
    }

    public Entry Write(Entry entry)
    {
        lock (recent)
        {
            entry = entry with { Seq = ++sequence, Time = DateTimeOffset.UtcNow };
            if (entry.Kind == "ClientSent") entry = entry with { SessionId = sessionId };
            var line = JsonSerializer.Serialize(entry, Json);
            var routine = entry is { Kind: "Probe", Source: "monitor", Status: 200 };
            logger.Write(routine ? LogEventLevel.Debug : LogEventLevel.Information, "{Json:l}", line);
            if (entry.HopIndex != null)
            {
                entry = entry with { RawLine = line };
                if (entry.SessionId == sessionId)
                {
                    session.Enqueue(entry);
                    if (session.Count > 2000) session.Dequeue();
                    if (entry.Kind == "ClientSent") { activeJourneys++; totalJourneys++; }
                    if (entry.Kind == "RetryExcluded") retries++;
                    if (entry.Kind is "ClientReceived" or "ClientDisconnected") activeJourneys--;
                }
            }
            recent.Enqueue(entry);
            if (recent.Count > 8192) recent.Dequeue();
            return entry;
        }
    }

    public Entry[] Read(string? requestId, string? kind, int limit, string? journeyId = null)
    {
        limit = Math.Clamp(limit, 1, 2000);
        bool Match(Entry e) => (requestId == null || e.RequestId == requestId)
            && (journeyId == null || e.JourneyId == journeyId)
            && (kind == null || e.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase));
        // Serve the usual live tail without touching disk. Trace queries also span restarts.
        if (requestId == null)
        {
            lock (recent)
            {
                var tail = recent.Where(Match).TakeLast(limit).ToArray();
                if (tail.Length == limit) return tail;
            }
        }
        var rows = new Queue<Entry>();
        var needle = requestId == null ? null : "\"requestId\":" + JsonSerializer.Serialize(requestId);
        foreach (var path in Directory.GetFiles(directory, "lb-*.json").Order(StringComparer.Ordinal))
        {
            StreamReader reader;
            try { reader = new(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); }
            catch (FileNotFoundException) { continue; } // A rolling file just expired.
            using (reader)
            while (reader.ReadLine() is { } line)
            {
                if (needle != null && !line.Contains(needle, StringComparison.Ordinal)) continue;
                try
                {
                    if (JsonSerializer.Deserialize<Entry>(line, Json) is { } entry && Match(entry))
                    {
                        rows.Enqueue(entry.HopIndex == null ? entry : entry with { RawLine = line });
                        if (rows.Count > limit) rows.Dequeue();
                    }
                }
                catch (JsonException) { /* Writer may still be flushing the final line. */ }
            }
        }
        return rows.ToArray();
    }

    record ReplayRequest(string Type, int Ticket, string RequestId, string JourneyId);
    record ReplayResult(int Ticket, Entry[] Hops);

    public async Task Stream(WebSocket socket, Func<object> state, CancellationToken token)
    {
        long cursor;
        lock (recent) cursor = sequence;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        // The stream loop owns all sends. Disk reads run on the receive side so
        // live telemetry continues to flow while a trace is being looked up.
        var replies = Channel.CreateBounded<ReplayResult>(1);
        var closed = Receive(socket, replies.Writer, stop);
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
            var last = 0L;
            do
            {
                Entry[] events;
                bool gap;
                replies.Reader.TryRead(out var replay);
                lock (recent)
                {
                    if (replay == null && cursor == sequence && Environment.TickCount64 - last < 500) continue;
                    gap = recent.Count > 0 && recent.Peek().Seq > cursor + 1;
                    events = recent.TakeLast((int)Math.Min(sequence - cursor, recent.Count)).ToArray();
                    cursor = sequence;
                }
                var payload = JsonSerializer.SerializeToUtf8Bytes(new { events, state = state(), gap, replay }, Json);
                await socket.SendAsync(payload, WebSocketMessageType.Text, true, stop.Token);
                last = Environment.TickCount64;
            } while (await timer.WaitForNextTickAsync(stop.Token));
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            await stop.CancelAsync();
            await closed;
            if (socket.State == WebSocketState.CloseReceived)
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
        }
    }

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
                    if (length == buffer.Length) return;
                    part = await socket.ReceiveAsync(buffer.AsMemory(length), stop.Token);
                    if (part.MessageType != WebSocketMessageType.Text) return;
                    length += part.Count;
                } while (!part.EndOfMessage);

                var query = JsonSerializer.Deserialize<ReplayRequest>(buffer.AsSpan(0, length), Json);
                if (query is not { Type: "replay", RequestId: not null } || !RequestIds.Valid(query.RequestId)
                    || !Guid.TryParseExact(query.JourneyId, "N", out _)) continue;
                var hops = Read(query.RequestId, null, 2000, query.JourneyId);
                await replies.WriteAsync(new(query.Ticket, hops), stop.Token);
            }
        }
        catch (JsonException) { }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally { await stop.CancelAsync(); }
    }

    public void Dispose() => logger.Dispose();
}
