using Relay.Balancing;
using Relay.Domain;
using Relay.Hosting;
using Relay.Observability;
using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using Xunit;

namespace Relay.Tests;

public class RoutingTests
{
    readonly Node[] nodes = [new("a", 1, 3), new("b", 2, 2), new("c", 3, 1)];
    readonly Pool pool;
    public RoutingTests()
    {
        pool = new(nodes, 2, 2);
        foreach (var node in nodes)
        {
            pool.Probe(node, true);
            pool.Probe(node, true);
        }
    }

    [Fact]
    public void RoundRobinCycles() =>
        Assert.Equal("abcabc", string.Concat(Enumerable.Range(0, 6).Select(_ => pool.Acquire(Algorithm.RoundRobin, "")!.Node.Id)));

    [Fact]
    public void WeightsAreProportional()
    {
        var selected = Enumerable.Range(0, 60).Select(_ => pool.Acquire(Algorithm.WeightedRoundRobin, "")!.Node).ToArray();
        Assert.Equal([30, 20, 10], nodes.Select(n => selected.Count(s => s == n)).ToArray());
    }

    [Fact]
    public void LeastConnectionsAccountsForInFlightWork()
    {
        var a = pool.Acquire(Algorithm.LeastConnections, "")!;
        var b = pool.Acquire(Algorithm.LeastConnections, "")!;
        Assert.NotSame(a.Node, b.Node);
        pool.Release(a.Node);
        Assert.Same(a.Node, pool.Acquire(Algorithm.LeastConnections, "")!.Node);
    }

    [Fact]
    public void HashIsStickyAndDistributesDistinctIps()
    {
        Node Route(string ip) => pool.Acquire(Algorithm.IpHash, ip)!.Node;
        Assert.Same(Route("10.0.0.1"), Route("10.0.0.1"));
        Assert.Equal(3, Enumerable.Range(1, 20).Select(i => Route($"10.0.0.{i}")).Distinct().Count());
    }

    [Theory]
    [InlineData(Algorithm.RoundRobin)]
    [InlineData(Algorithm.WeightedRoundRobin)]
    [InlineData(Algorithm.LeastConnections)]
    [InlineData(Algorithm.IpHash)]
    public void ThresholdsExcludeAndRecover(Algorithm algorithm)
    {
        var node = nodes[0];
        pool.Drain(nodes[1], true);
        pool.Drain(nodes[2], true);
        Assert.Null(pool.Probe(node, false));
        Assert.NotNull(pool.Acquire(algorithm, ""));
        Assert.Equal("Unhealthy", pool.Probe(node, false));
        Assert.Null(pool.Acquire(algorithm, ""));
        Assert.Null(pool.Probe(node, true));
        Assert.Null(pool.Acquire(algorithm, ""));
        Assert.Equal("Healthy", pool.Probe(node, true));
        Assert.Same(node, pool.Acquire(algorithm, "")!.Node);
    }
}

public class HttpTests : IAsyncLifetime
{
    [Fact]
    public void RoutineSuccessfulProbesStayInFilesAndQuietConsole()
    {
        var root = Directory.CreateTempSubdirectory("relay-console-").FullName;
        var original = Console.Out;
        using var output = new StringWriter();
        try
        {
            Console.SetOut(output);
            using (var journal = new Journal(Path.Combine(root, "logs"), verboseProbes: false))
            {
                journal.Write(new Entry("Probe", "monitor", Node: "worker-1", Status: 200));
                journal.Write(new Entry("Healthy", "monitor", Node: "worker-1", Status: 200));
                journal.Write(new Entry("Probe", "monitor", Node: "worker-1", Status: 503));
            }
            var stdout = output.ToString();
            Assert.DoesNotContain("\"kind\":\"Probe\",\"source\":\"monitor\",\"node\":\"worker-1\",\"status\":200", stdout);
            Assert.Contains("\"kind\":\"Healthy\"", stdout);
            var file = File.ReadAllText(Directory.GetFiles(Path.Combine(root, "logs")).Single());
            Assert.Contains("\"kind\":\"Probe\"", file);
            Assert.Contains("\"status\":200", file);
            Assert.Contains("\"status\":503", stdout);
        }
        finally
        {
            Console.SetOut(original);
            Directory.Delete(root, true);
        }
    }

    static readonly string[] Direct =
        ["ClientSent", "ProxyReceived", "AlgorithmSelected", "ForwardingToWorker",
         "WorkerResponded", "ProxyCompleted", "ClientReceived"];
    static readonly string[] Detour =
        ["ClientSent", "ProxyReceived", "AlgorithmSelected", "ForwardingToWorker",
         "WorkerFailed", "RetryExcluded", "ForwardingToWorker", "WorkerResponded",
         "ProxyCompleted", "ClientReceived"];

    async Task<JsonElement> Session() =>
        (await http.GetFromJsonAsync<JsonElement>("/api/state")).GetProperty("session");

    async Task<Entry[]> Tail() =>
        (await http.GetFromJsonAsync<Entry[]>("/api/logs?session=true"))!;

    async Task<JsonElement> DispatchOne(Dispatch options)
    {
        using var result = await http.PostAsJsonAsync("/api/journey/send", options);
        result.EnsureSuccessStatusCode();
        return await result.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task BurstRunsFiveConcurrentProxyJourneysWithIndependentRetries()
    {
        var pending = Post("traffic/burst?count=5&delayMs=350&failOnce=true&batchId=fa110001");
        await Until(async () => (await Session()).GetProperty("activeJourneys").GetInt32() == 5);
        await pending;
        var rows = await Tail();
        var groups = rows.GroupBy(e => e.JourneyId).ToArray();
        Assert.Equal(5, groups.Length);
        Assert.Equal(5, rows.Select(e => e.RequestId).Distinct().Count());
        Assert.Equal(3, rows.Where(e => e.HopIndex == 4).Select(e => e.Node).Distinct().Count());
        foreach (var group in groups)
        {
            var hops = group.ToArray();
            Assert.Equal(Detour, hops.Select(e => e.Kind));
            Assert.StartsWith("fa110001-", hops[0].RequestId);
            Assert.Equal(503, hops[4].Status);
            Assert.NotEqual(hops[3].Node, hops[6].Node);
            Assert.Equal(200, hops[7].Status);
        }
    }

    [Fact]
    public async Task ColdStartSingleDispatchAndStoppedWorkerReplayUseRealFiles()
    {
        await Task.Delay(350);
        Assert.Equal(0, (await Session()).GetProperty("activeJourneys").GetInt32());
        Assert.Equal(0, (await Session()).GetProperty("totalJourneys").GetInt32());
        Assert.Empty(await Tail());
        var pending = DispatchOne(new("single", 350, Headers: new() { ["X-Test"] = "relay" }));
        await Until(async () => (await Session()).GetProperty("activeJourneys").GetInt32() == 1);
        var result = await pending;
        var entries = await Tail();
        Assert.Equal(Direct, entries.Select(e => e.Kind));
        Assert.All(entries, e => Assert.Equal("single", e.RequestId));
        Assert.Equal(1, (await Session()).GetProperty("totalJourneys").GetInt32());
        Assert.Equal(0, (await Session()).GetProperty("activeJourneys").GetInt32());
        Assert.Equal("relay", result.GetProperty("response").GetProperty("headers").GetProperty("X-Test").GetString());
        Assert.Equal(entries.First().Seq, result.GetProperty("startSeq").GetInt64());
        Assert.Equal(entries.Last().Seq, result.GetProperty("endSeq").GetInt64());

        await Post("session/reset");
        Assert.Empty(await Tail());
        await Post("nodes/worker-1/kill");
        await Until(async () => (await Logs(null, "Unhealthy")).Any(e => e.Node == "worker-1"));
        var retry = await DispatchOne(new("single", 1, Target: "worker-1"));
        var live = await Tail();
        Assert.Equal(Detour, live.Select(e => e.Kind));
        Assert.Equal(Enumerable.Range(1, live.Length), live.Select(e => e.HopIndex!.Value));
        Assert.Equal("worker-1", live[4].Node);
        Assert.Equal(502, live[4].Status);
        Assert.NotEqual("worker-1", live[6].Node);
        Assert.Equal("worker", live[7].Source);
        Assert.Equal(200, live.Last().Status);
        Assert.All(live, e => {
            Assert.NotNull(e.Node);
            Assert.NotNull(e.Status);
            Assert.NotNull(e.LatencyMs);
            Assert.Equal("single", e.RequestId);
        });
        await Post("session/reset");
        var journeyId = retry.GetProperty("journeyId").GetString();
        var replay = (await http.GetFromJsonAsync<Entry[]>($"/api/logs?requestId=single&journeyId={journeyId}"))!;
        Assert.Equal(live.Select(e => e.RawLine), replay.Select(e => e.RawLine));
        var file = Directory.GetFiles(Path.Combine(settings.Root, "logs")).Single();
        using var reader = new StreamReader(File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        var saved = reader.ReadToEnd().Split('\n').Where(line => line.Contains(journeyId!)).Select(line => line.TrimEnd('\r'));
        Assert.Equal(saved, replay.Select(e => e.RawLine));
        Assert.Empty(await Tail());
    }

    [Fact]
    public async Task RestartLeavesSessionEmptyWhileSavedJourneySurvives()
    {
        await DispatchOne(new("before-restart", 5, FailOnce: true));
        var lines = (await Tail()).Select(e => e.RawLine).ToArray();
        await app.StopAsync();
        await app.DisposeAsync();
        app = RelayApp.Build(settings);
        await app.StartAsync();
        await Task.Delay(350);
        Assert.Empty(await Tail());
        Assert.Equal(0, (await Session()).GetProperty("totalJourneys").GetInt32());
        var replay = await Logs("before-restart");
        Assert.Equal(Detour, replay.Select(e => e.Kind));
        Assert.Equal(lines, replay.Select(e => e.RawLine));
    }

    [Fact]
    public async Task LoadGeneratorOnlyRunsOnExplicitStart()
    {
        Assert.Empty(await Tail());
        await Post("traffic/start");
        await Until(async () => (await Tail()).Any(e => e.Kind == "ClientReceived"));
        await Post("session/reset");
        await Task.Delay(650);
        Assert.Empty(await Tail());
    }

    [Fact]
    public async Task ResetExcludesLateHopsAndDoesNotEraseOldRequests()
    {
        var pending = DispatchOne(new("old", 400));
        await Until(async () => (await Tail()).Any(e => e.Kind == "ForwardingToWorker"));
        await Post("session/reset");
        await pending;
        Assert.Empty(await Tail());
        Assert.Equal(0, (await Session()).GetProperty("activeJourneys").GetInt32());
        Assert.Equal(Direct, (await Logs("old")).Select(e => e.Kind));
    }

    readonly Settings settings = new(Directory.CreateTempSubdirectory("relay-test-").FullName,
        Port: 58200, FirstWorker: 58201, ProbeMs: 80, ConsoleLog: false);
    readonly HttpClient http = new() { BaseAddress = new("http://127.0.0.1:58200") };
    Microsoft.AspNetCore.Builder.WebApplication app = null!;

    public async Task InitializeAsync()
    {
        app = RelayApp.Build(settings);
        await app.StartAsync();
        await Until(async () => (await Logs(null, "Healthy")).Length >= 3);
    }

    public async Task DisposeAsync()
    {
        http.Dispose();
        await app.StopAsync();
        await app.DisposeAsync();
        Directory.Delete(settings.Root, true);
    }

    static async Task Until(Func<Task<bool>> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        while (!await ready()) await Task.Delay(25, timeout.Token);
    }

    async Task<Entry[]> Logs(string? id = null, string? kind = null) =>
        (await http.GetFromJsonAsync<Entry[]>("/api/logs?limit=200"
            + (id == null ? "" : $"&requestId={id}") + (kind == null ? "" : $"&kind={kind}")))!;

    async Task Post(string path) => (await http.PostAsync("/api/" + path, null)).EnsureSuccessStatusCode();

    [Fact]
    public async Task WorkerBodySurvivesForwarding()
    {
        var body = await http.GetFromJsonAsync<JsonElement>("/work?delayMs=15");
        Assert.Equal("worker-1", body.GetProperty("node").GetString());
        Assert.Equal(15, body.GetProperty("delayMs").GetInt32());
    }

    [Fact]
    public async Task RetryCorrelatesWorkerProxyFileAndUiStream()
    {
        using var ws = new ClientWebSocket();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        await ws.ConnectAsync(new("ws://127.0.0.1:58200/api/events"), timeout.Token);
        var buf = new byte[131072];
        await ws.ReceiveAsync(buf, timeout.Token);
        const string id = "integration-trace";
        using var request = new HttpRequestMessage(HttpMethod.Get, "/work?delayMs=5&inject=1");
        request.Headers.Add("X-Request-Id", id);
        using var result = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal(id, result.Headers.GetValues("X-Request-Id").Single());
        var streamed = new List<Entry>();
        while (!streamed.Any(e => e.Kind == "ClientReceived"))
        {
            var frame = await ws.ReceiveAsync(buf, timeout.Token);
            Assert.True(frame.EndOfMessage);
            using var doc = JsonDocument.Parse(buf.AsMemory(0, frame.Count));
            streamed.AddRange(doc.RootElement.GetProperty("events").Deserialize<Entry[]>(Journal.Json)!.Where(e => e.RequestId == id));
        }
        var logs = await Logs(id);
        Assert.Equal(logs.Select(e => e.Seq), streamed.Select(e => e.Seq));
        Assert.Equal(Detour, logs.Select(e => e.Kind));
        Assert.Equal(2, logs.Count(e => e.Source == "worker"));
        Assert.Equal("http-edge", logs.Last().Source);
        Assert.Equal(logs.Select(e => e.RawLine), streamed.Select(e => e.RawLine));
        Assert.Contains(logs, e => e.Kind == "RetryExcluded" && e.Status == 503);
        Assert.Equal(2, logs.Where(e => e.Kind == "ForwardingToWorker").Select(e => e.Node).Distinct().Count());
        Assert.Equal(200, logs.Last().Status);
        var file = Directory.GetFiles(Path.Combine(settings.Root, "logs")).Single();
        using var reader = new StreamReader(File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        Assert.Contains(id, reader.ReadToEnd());
    }

    [Fact]
    public async Task SocketReplayReadsSavedHopsWithoutDispatchingAfterReset()
    {
        var receipt = await DispatchOne(new("socket-replay", 1, FailOnce: true));
        var live = await Tail();
        await Post("session/reset");
        using var socket = new ClientWebSocket();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        await socket.ConnectAsync(new("ws://127.0.0.1:58200/api/events"), timeout.Token);
        var query = JsonSerializer.SerializeToUtf8Bytes(new {
            type = "replay", ticket = 42, requestId = "socket-replay", journeyId = receipt.GetProperty("journeyId")
        });
        await socket.SendAsync(query, WebSocketMessageType.Text, true, timeout.Token);
        var buffer = new byte[131072];
        while (true)
        {
            var frame = await socket.ReceiveAsync(buffer, timeout.Token);
            Assert.True(frame.EndOfMessage);
            using var doc = JsonDocument.Parse(buffer.AsMemory(0, frame.Count));
            if (!doc.RootElement.TryGetProperty("replay", out var replay)) continue;
            Assert.Equal(42, replay.GetProperty("ticket").GetInt32());
            var hops = replay.GetProperty("hops").Deserialize<Entry[]>(Journal.Json)!;
            Assert.Equal(Detour, hops.Select(e => e.Kind));
            Assert.Equal(live.Select(e => e.RawLine), hops.Select(e => e.RawLine));
            break;
        }
        Assert.Empty(await Tail());
        Assert.Equal(0, (await Session()).GetProperty("totalJourneys").GetInt32());
    }

    [Fact]
    public async Task LiveKillAndRecoveryFollowProbes()
    {
        await Post("nodes/worker-1/kill");
        await Until(async () => (await Logs(null, "Unhealthy")).Any(e => e.Node == "worker-1"));
        for (int i = 0; i < 6; i++)
            Assert.NotEqual("worker-1", (await http.GetAsync("/work")).Headers.GetValues("X-Backend").Single());
        await Post("nodes/worker-1/revive");
        await Until(async () => (await Logs(null, "Healthy")).Count(e => e.Node == "worker-1") == 2);
        await Post("traffic/burst?count=6");
        Assert.Contains((await Logs(null, "ForwardingToWorker")).TakeLast(6), e => e.Node == "worker-1");
    }

    [Fact]
    public async Task DrainPreservesActiveRequestAndRejectsNewOnes()
    {
        var pending = http.GetAsync("/work?delayMs=500");
        await Until(async () => (await Logs(null, "ForwardingToWorker")).Length == 1);
        foreach (int i in new[] { 1, 2, 3 }) await Post($"nodes/worker-{i}/drain");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.GetAsync("/work")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pending).StatusCode);
        await Post("nodes/worker-1/resume");
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/work")).StatusCode);
    }
}
