using System.Text.Json.Serialization;
using Relay;

var settings = new Settings(
    Directory.GetCurrentDirectory(),
    Port: ReadPort("RELAY_PORT", 5080),
    FirstWorker: ReadPort("RELAY_FIRST_WORKER", 5101),
    VerboseProbes: bool.TryParse(Environment.GetEnvironmentVariable("RELAY_VERBOSE_PROBES"), out var verbose) && verbose,
    UnhealthyAfter: ReadThreshold("UNHEALTHY_AFTER"),
    HealthyAfter: ReadThreshold("HEALTHY_AFTER"));
await using var app = RelayApp.Build(settings);
Console.Error.WriteLine($"Relay dashboard  {settings.Url}");
await app.RunAsync();

static int ReadThreshold(string name) =>
    int.TryParse(Environment.GetEnvironmentVariable(name), out var n) && n > 0 ? n : 2;

static int ReadPort(string name, int fallback) =>
    int.TryParse(Environment.GetEnvironmentVariable(name), out var n) && n is > 0 and <= 65533 ? n : fallback;

namespace Relay
{
    public record Settings(string Root, int Port = 5080, int FirstWorker = 5101, int ProbeMs = 1000,
        int UnhealthyAfter = 2, int HealthyAfter = 2, int TimeoutMs = 3000, bool ConsoleLog = true,
        bool VerboseProbes = false)
    {
        public string Url => $"http://127.0.0.1:{Port}";
    }

    public record Change(Algorithm? Algorithm, int? Rps, int? DelayMs, int? ErrorPercent);

    public static class RelayApp
    {
        public static WebApplication Build(Settings settings)
        {
            var web = Path.Combine(settings.Root, "src", "web", "dist");
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions {
                ContentRootPath = settings.Root, WebRootPath = Directory.Exists(web) ? web : null
            });
            builder.WebHost.UseUrls(settings.Url);
            builder.Logging.ClearProviders();
            builder.Logging.AddConsole().SetMinimumLevel(LogLevel.Warning);
            var services = builder.Services;
            services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
            services.AddSingleton(settings);
            services.AddSingleton(new Pool(Enumerable.Range(0, 3)
                .Select(i => new Node($"worker-{i + 1}", settings.FirstWorker + i, 3 - i)).ToArray(),
                settings.UnhealthyAfter, settings.HealthyAfter));
            services.AddSingleton(_ => new Journal(Path.Combine(settings.Root, "logs"), settings.ConsoleLog, settings.VerboseProbes));
            services.AddSingleton(_ => new HttpClient(new SocketsHttpHandler {
                UseProxy = false, UseCookies = false, AllowAutoRedirect = false
            }) { Timeout = Timeout.InfiniteTimeSpan });
            services.AddSingleton<Workers>();
            services.AddSingleton<Journeys>();
            services.AddHostedService(sp => sp.GetRequiredService<Workers>());
            services.AddSingleton<MonitorService>();
            services.AddHostedService(sp => sp.GetRequiredService<MonitorService>());
            services.AddSingleton<Metrics>();
            services.AddHostedService<Sampler>();
            services.AddSingleton<Traffic>();
            services.AddHostedService(sp => sp.GetRequiredService<Traffic>());
            services.AddSingleton<Proxy>();
            var server = builder.Build();
            var pool = server.Services.GetRequiredService<Pool>();
            var workers = server.Services.GetRequiredService<Workers>();
            var log = server.Services.GetRequiredService<Journal>();
            var traffic = server.Services.GetRequiredService<Traffic>();
            var metrics = server.Services.GetRequiredService<Metrics>();

            object State() => new {
                nodes = pool.Snapshot(workers), config = traffic.Config, samples = metrics.History(),
                session = log.Session(), settings.ProbeMs, settings.UnhealthyAfter, settings.HealthyAfter
            };

            if (Directory.Exists(web))
            {
                server.UseDefaultFiles();
                server.UseStaticFiles();
            }
            server.UseWebSockets();
            server.MapGet("/work", (HttpContext ctx, Proxy proxy) => proxy.Forward(ctx));
            server.MapGet("/fail", (HttpContext ctx, Proxy proxy) => proxy.Forward(ctx));
            server.MapGet("/api/state", () => Results.Json(State(), Journal.Json));
            server.MapGet("/api/logs", (string? requestId, string? kind, int? limit, string? journeyId, bool? session) =>
                Results.Json(session == true
                    ? log.SessionTail(2000).Where(e => (requestId == null || requestId == e.RequestId)
                        && (kind == null || e.Kind == kind) && (journeyId == null || e.JourneyId == journeyId))
                        .TakeLast(Math.Clamp(limit ?? 150, 1, 2000)).ToArray()
                    : log.Read(requestId, kind, limit ?? 150, journeyId), Journal.Json));
            server.MapPost("/api/session/reset", () =>
            {
                if (traffic.Config.Running) traffic.Update(c => c with { Running = false });
                return Results.Ok(log.Reset());
            });
            server.MapPost("/api/journey/send", (Dispatch? options, HttpContext ctx, Journeys journeys) =>
                journeys.DispatchOne(options ?? new(), ctx));
            server.MapGet("/api/events", async (HttpContext ctx) =>
            {
                if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
                using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
                await log.Stream(socket, State, ctx.RequestAborted);
            });
            server.MapPost("/api/traffic/config", (Change change) =>
            {
                if (change.Rps is < 1 or > 50 || change.DelayMs is < 0 or > 5000 ||
                    change.ErrorPercent is < 0 or > 100 || (change.Algorithm is { } a && !Enum.IsDefined(a)))
                    return Results.BadRequest();
                return Results.Ok(traffic.Update(c => c with {
                    Rps = change.Rps ?? c.Rps, DelayMs = change.DelayMs ?? c.DelayMs,
                    Algorithm = change.Algorithm ?? c.Algorithm, ErrorPercent = change.ErrorPercent ?? c.ErrorPercent
                }));
            });
            server.MapPost("/api/traffic/start", () => traffic.Update(c => c with { Running = true }));
            server.MapPost("/api/traffic/stop", () => traffic.Update(c => c with { Running = false }));
            server.MapPost("/api/traffic/burst", async (int? count, int? delayMs, bool? failOnce, string? batchId, CancellationToken token) =>
            {
                if (count is < 1 or > 100 || delayMs is < 0 or > 5000 ||
                    batchId != null && (batchId.Length != 8 || !batchId.All(char.IsAsciiHexDigit)))
                    return Results.BadRequest();
                await traffic.Burst(count ?? 10, token, delayMs, failOnce, batchId);
                return Results.Ok();
            });
            server.MapPost("/api/nodes/{id}/{action}", async (string id, string action, CancellationToken token) =>
            {
                var node = pool.Nodes.SingleOrDefault(n => n.Id == id);
                if (node == null) return Results.NotFound();
                switch (action)
                {
                    case "kill": case "revive":
                        await workers.SetRunning(node, action == "revive", token);
                        break;
                    case "drain": case "resume":
                        pool.Drain(node, action == "drain");
                        log.Write(new(action == "drain" ? "Draining" : "Resumed", "control", Node: id));
                        break;
                    default: return Results.BadRequest();
                }
                return Results.Ok();
            });
            return server;
        }
    }
}
