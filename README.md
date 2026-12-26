# Relay

Follow a real GET through selection, retries, health checks and replay in the [backend architecture guide](BACKEND_ARCHITECTURE.md). Each backend source file includes English and Uzbek teaching notes.

Relay starts in **Single-Packet Journey Mode**. The ASP.NET Core gateway serves a React dashboard, proxies GET requests to three real Kestrel applications, and streams structured log entries over a WebSocket. All four listeners share one .NET process. Each worker has its own loopback port.

![Relay cockpit at the load balancer with five real packets splitting across three worker lanes](burst.png)

## Run on Windows

Use Node.js 24 with npm, the .NET 10 runtime, and a .NET 10 or 11 SDK. From the solution folder, run the following in PowerShell.

```powershell
.\start.cmd
```

Open [Relay](http://127.0.0.1:5080). The launcher installs the locked npm dependencies, builds both projects and starts the listeners. It sends **zero work requests**. Periodic HTTP health probes update worker readiness separately. They never dispatch a packet or populate the journey drawer. Use Ctrl+C to shut down.

For a previously built copy, run `dotnet src/Relay/bin/Release/net10.0/Relay.dll` from the same folder. For UI development, run `npm.cmd --prefix src/web run dev` alongside the gateway. Vite proxies the API and WebSocket.

## Avatar mode

**Send Burst (5)** starts five concurrent GETs through the proxy. From an empty session you ride the first packet and see four companions. With a hero selected, Relay rewinds its playback alongside five new packets. This adds exactly five HTTP journeys. Worker delay and Fail once apply to each new request. The routing algorithm assigns the workers, while First attempt, Request ID and custom headers apply only to **Send 1 Request**.

Each glowing orb represents a separate logged journey. Click the orb, its tag or a row in Live logs to switch to that packet at its recorded hop. The selected lane is marked **POV**. The camera passes through that portal, leaving other lanes out of sight until the return paths merge. A burst may finish before playback reaches the fork. The active counter tracks HTTP work and the cockpit shows the recorded hops.

The cockpit groups the session's recent log rows by journey ID. It aligns the selected burst for playback and uses the same minimum hop display time as the hero for neighboring requests. An older trace can replay alone after its neighbors leave the session buffer. A live worker health change never changes a recorded assignment.

Cockpit POV opens a Three.js tunnel when a journey starts. The cyan request travels through the proxy and into its assigned lane. At `WorkerResponded`, the camera turns 180° inside the worker gate and the visor shows **RESPONSE**. The packet returns through the same proxy at `ProxyCompleted` and reaches its starting point at `ClientReceived`. Successful responses glow emerald. Errors use red or amber. If all attempts fail, the return begins at `ProxyCompleted`. Each sibling follows its own recorded hops, so you can see returning packets pass while your request retries.

Selecting a distant log row jumps directly to its gate. The elapsed time and latency come from the log. Worker pills show current health and activity even during replay.

HTTP 502 and 503 failures flash red. After the proxy excludes the failed worker, the next forwarding hop steers the camera toward the worker selected for the retry. External requests show their http-edge ingress and egress boundaries. Select **Topology Map** to see the full route or use Relay in a browser without WebGL 2.

Use ArrowRight or D for the next recorded hop, ArrowLeft or A for the previous hop, Space to play or pause and R to reload the current requestId and journeyId trace from retained JSON over the existing WebSocket. These keys are inactive in text fields and dialogs. Replay only reads saved log lines. It sends no HTTP request. Reduced-motion preferences skip camera interpolation and shield animation.

Press **F** or select **Fullscreen** in the cockpit to enter browser fullscreen. Use **Esc**, **F** or **Exit Fullscreen** to return to the dashboard. The floating controls use your existing request settings. The speed selector changes the camera and all neighboring packets together. The default **0.5×** gives each hop 2.25 seconds, including two seconds of travel. Choose 0.25×, 0.5×, 1× or 2× without changing the actual request or its recorded latency.

## Follow a single packet

1. Wait for the three workers to become healthy. Select a routing algorithm and optionally set a request ID, first-attempt worker, delay, or test headers.
2. Select **Send 1 Request**. The manual client issues one HTTP GET through the gateway. A retry belongs to the same journey. An active count of zero during playback means the HTTP request already finished.
3. Use **Pause**, **Prev**, **Next** or the hop markers to inspect individual events. **Play Journey** continues playback. The camera waits for the next recorded event if it hasn't arrived yet. The visor displays measured elapsed time.
4. Pick a row in **Live logs** to focus its exact hop. The **Journey Inspector** shows the original JSON line. **Replay Same Request** reads the trace from disk without dispatching more HTTP work. **Follow latest** returns to the newest session request.
5. **Reset session** clears counters, packet and drawer for all connected dashboards. It stops any explicitly started load test. Requests already in flight can finish in their original session. Reset preserves the rolling files. To reopen an older journey, enter the full request ID in the search box and press Enter.

The optional **Load test** dialog retains the continuous generator and ten-request burst for comparison. The generation loop waits for an explicit start.

### Reproduce a real detour

- Check **Fail once** to route the first attempt to the worker's `/fail` endpoint. It returns HTTP 503. The proxy excludes it and retries on another eligible worker.
- To test a connection failure, use the power button to stop worker 1. Wait for the health monitor to show 2/3 healthy. Choose **Test worker-1** under **First attempt**, then send one request. This explicit test tries the closed listener even after the monitor marks it unhealthy. Expect a proxy-observed 502 and a retry on a healthy worker. Revive the listener afterward.
- Normal scheduling excludes unhealthy and draining workers. Click a worker name to drain it while existing requests finish. An explicit test cannot override a drain.
- The proxy uses HttpClient with ResponseHeadersRead and a linked cancellation token for the three-second attempt deadline. A delay above 3000 ms can produce two timeouts and a final 504.

### Routing

RoundRobin cycles through eligible workers. WeightedRoundRobin uses smooth weights of 3, 2 and 1. LeastConnections reserves a connection during selection. IpHash uses the TCP peer address, so the built-in loopback client stays on one healthy worker. HTTP probes use a one-second PeriodicTimer, a 750 ms timeout and two consecutive failures or successes for transitions. Set `$env:UNHEALTHY_AFTER` and `$env:HEALTHY_AFTER` before launch to change the thresholds.

## Dispatch from PowerShell

```powershell
$api = 'http://127.0.0.1:5080/api'
Invoke-RestMethod -Method Post "$api/session/reset"
$body = @{
  requestId = "manual-" + [guid]::NewGuid().ToString("N")
  delayMs = 150
  target = "worker-1"
  failOnce = $true
  headers = @{ "X-Lab" = "journey" }
} | ConvertTo-Json
$receipt = Invoke-RestMethod -Method Post "$api/journey/send" -ContentType "application/json" -Body $body
$receipt
Invoke-RestMethod "$api/logs?requestId=$($receipt.requestId)&journeyId=$($receipt.journeyId)" |
  Format-Table seq,hopIndex,kind,source,node,status,latencyMs,elapsedMs
```

All fields are optional. The API accepts an empty body or `{}`. IDs allow 1–64 ASCII letters, digits, hyphens and underscores. The delay range is 0–5000 ms. Custom headers use X- names with printable ASCII values, up to 16 headers and 512 characters per value. X-Request-Id and X-Relay-* are reserved. Use test values only. The actual worker echoes the accepted headers in the response. The dispatch receipt includes requestId, journeyId, startSeq, endSeq, the proxied status and the response body.

An external manual GET also creates a journey.

```powershell
curl.exe -i -H "X-Request-Id: curl-example" "http://127.0.0.1:5080/work?delayMs=200&inject=1"
```

For Relay's own manual client, ClientSent marks dispatch and ClientReceived follows reading the response body. For external callers the two events carry `source: "http-edge"`. They mark observed HTTP ingress and server-side response completion. The server cannot verify that an external application consumed its response. An observed disconnect is recorded as ClientDisconnected.

## Console and health probes

Health probes continue at one-second intervals. Every probe, including successful HTTP 200 checks, is written to the rolling JSON files and can be inspected through the Probes filter or `/api/logs?kind=Probe`. Default console output suppresses only successful 200 monitor probes. Worker startup, health transitions, failed probes and journey events remain visible. Set `$env:RELAY_VERBOSE_PROBES = 'true'` before starting Relay to show every probe in stdout.

## Log format and replay

A successful trip records ClientSent → ProxyReceived → AlgorithmSelected → ForwardingToWorker → WorkerResponded → ProxyCompleted → ClientReceived. A failed attempt adds WorkerFailed → RetryExcluded → ForwardingToWorker before the healthy response. With no eligible worker, the proxy completes with an error and no fabricated worker response.

Serilog writes one JSON object per line to the console and `./logs/lb-*.json`. Files roll daily or at 4 MiB with eight retained. The [captured ten-hop trace](sample-trace.jsonl) is an example from a running instance. Relay never loads this example to populate the dashboard.

- `seq` orders all journal entries within a server run. Probe records can create gaps in a journey's range. `hopIndex` starts at 1 for each request. A unique `journeyId` separates repeated uses of one requestId. Search selects the latest saved match. Clicking a specific row reopens that exact journey.
- `status` is 0 until an HTTP result is available. `elapsedMs` measures time since dispatch. `latencyMs` measures worker processing or forwarding where available and elapsed time at other boundaries.
- WebSocket and log API journey entries include `rawLine`, the exact serialized line excluding its terminator. The inspector uses this text directly. The server's session ID and `sessionStartSeq` keep prior runs and late results from before a reset out of the view.
- The session tail holds up to 2000 hops. The drawer displays the newest 200 matching rows. Historical request-ID queries read retained files. Reconnecting can restore rows without animating old traffic.

## Endpoints

The unauthenticated local lab binds to 127.0.0.1. The gateway uses port 5080. Workers 5101, 5102 and 5103 expose GET /health, /work and /fail directly.

| Method | Gateway route | Purpose |
| --- | --- | --- |
| POST | `/api/journey/send` | Dispatch exactly one manual request |
| POST | `/api/session/reset` | Move the session cursor and reset journey counters |
| GET | `/api/state` | Session counts, node states, configuration and process-wide load test samples |
| GET | `/api/logs?session=true` | Current journey hops only |
| GET | `/api/logs?requestId=...&journeyId=...` | Read a saved trace. Optional kind and limit filters, limit 1–2000 |
| WebSocket | `/api/events` | Frames with events, state and a gap indicator |
| GET | `/work?delayMs=250` | Manual proxy request. Optional inject=1 and target=worker-1 |
| GET | `/fail?percent=50&delayMs=80` | Independent failure probability on each attempt, default 100% |
| POST | `/api/nodes/worker-1/kill` | Substitute any worker ID and kill, revive, drain or resume |
| POST | `/api/traffic/config` | Partial JSON with algorithm, rps (1–50), delayMs (0–5000), errorPercent (0–100) |
| POST | `/api/traffic/start`, `/api/traffic/stop`, `/api/traffic/burst?count=10` | Explicit load tests only |

## Verification

```powershell
dotnet build LoadBalancer.slnx -c Release
dotnet test LoadBalancer.slnx -c Release --no-build
npm.cmd --prefix src/web run build
```

Backend integration tests use ports 58200–58203 and isolated temporary logs. They cover cold startup, live HTTP, all routing algorithms, worker recovery and draining, stopped-port retry, WebSocket correlation, reset during a request, saved replay after a server restart, and quiet console probes with retained file entries.

Run browser tests with the dashboard running and all workers available. These tests reset the session, send real requests, stop and revive worker 1, exercise avatar keyboard controls and camera modes, and verify replay creates no journey. After installing npm dependencies, install the Playwright browser once or set `$env:CHROMIUM_PATH` to an existing Chromium executable.

```powershell
.\src\web\node_modules\.bin\playwright.cmd install chromium --only-shell
npm.cmd --prefix src/web test
```
