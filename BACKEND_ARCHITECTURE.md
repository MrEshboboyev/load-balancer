# How Relay balances an HTTP request

Start with [ReverseProxyService.Forward](src/Relay/Proxy/ReverseProxyService.cs). It follows a single GET from the gateway to a worker and back. Then read [Pool.Acquire](src/Relay/Balancing/Pool.cs) to see why two concurrent requests can make different decisions.

Relay runs four Kestrel listeners in one .NET process. The gateway listens on `127.0.0.1:5080`. Workers listen on `5101`, `5102` and `5103`. Calls between them travel over HTTP. Sharing a process lets the listeners coordinate a journey and its log without a separate tracing service.

**UZ** — Bitta jarayonda to'rtta port ishlaydi. Proksi har bir so'rovni haqiqiy HTTP orqali tanlangan ishchi serverga uzatadi.

## Follow one request

```mermaid
sequenceDiagram
    participant C as Client
    participant P as ReverseProxyService
    participant B as Pool and strategy
    participant W as First worker
    participant R as Alternate worker
    participant J as Journey and Journal
    C->>P: GET /work
    P->>J: ProxyReceived, AlgorithmSelected
    P->>B: Filter, select and reserve
    B-->>P: Worker and active counts
    P->>J: ForwardingToWorker
    P->>W: GET with attempt 1
    W-->>P: Worker result or transport failure
    P->>B: Release reservation
    opt First attempt fails with 5xx and client is connected
        P->>J: RetryExcluded
        P->>B: Reserve another eligible worker
        opt An alternate is available
            P->>J: ForwardingToWorker
            P->>R: GET with attempt 2
            R-->>P: Final result
            P->>B: Release reservation
        end
    end
    P->>J: ProxyCompleted
    P-->>C: HTTP status and JSON
    C->>J: ClientReceived for the internal client
```

1. **Client.** `POST /api/journey/send` calls [JourneyDispatcher](src/Relay/Traffic/JourneyDispatcher.cs). It validates the optional ID, target, delay and headers, logs `ClientSent`, then sends a GET to the gateway. A direct GET from curl starts at the HTTP edge. The proxy records what it can observe there with `source = http-edge`.
2. **Proxy.** [CorrelatedHttpClient](src/Relay/Proxy/CorrelatedHttpClient.cs) supplies a one-use internal key for each loopback handoff. The recipient consumes it atomically. Two calls can reuse a public `requestId` and still have distinct `journeyId` values. The proxy captures the algorithm, IP and test options in `ProxyRequestContext` once per request.
3. **Strategy.** [Pool](src/Relay/Balancing/Pool.cs) excludes draining, unhealthy and previously failed nodes. An explicit first-attempt test target can reach a stopped port, but cannot override draining. Under one lock, the pool filters, asks [LoadBalancerSelector](src/Relay/Balancing/LoadBalancerSelector.cs) to choose a node, increments its counters and copies the connection counts. The lock is released before HTTP begins.
4. **Worker.** [ProxyForwarder](src/Relay/Proxy/ProxyForwarder.cs) records `ForwardingToWorker` and starts an attempt with a three-second deadline. It preserves the query string and maps approved headers. The client uses `ResponseHeadersRead` and the same cancellation token for reading the small JSON body. [WorkerEndpoints](src/Relay/Workers/WorkerEndpoints.cs) applies the requested delay and records the actual result. If the worker cannot respond, the proxy records the failure. [Journey.WorkerResult](src/Relay/Observability/Journey.cs) records only the first observation per attempt.
5. **Failover.** The proxy releases the reservation in a `finally` block. [FailoverPolicy](src/Relay/Proxy/FailoverPolicy.cs) allows one retry after a 5xx while the client remains connected. The next selection excludes the failed node. The proxy discards the failed body before retrying. If no alternate exists, the last failure stands. An initially empty pool returns 503.
6. **Response.** The proxy records `ProxyCompleted`, writes the status, optional `X-Backend` and JSON, then completes the response. The manual client records `ClientReceived` after reading the body. With external HTTP, the final hop confirms completion of the server write. A disconnect is recorded as `ClientDisconnected`.
7. **Logs and replay.** [Journal](src/Relay/Observability/Journal.cs) serializes each hop as it happens. It assigns a process-wide `seq` and UTC timestamp, writes the JSON, then attaches the exact text as `rawLine` for the inspector. [TelemetryBroadcaster](src/Relay/Observability/TelemetryBroadcaster.cs) publishes the event. [LogFileReader](src/Relay/Observability/LogFileReader.cs) recovers an earlier attempt sequence from retained files.

**UZ** — Bitta safarda ikki urinish bo'lishi mumkin. Birinchi ishchi xato bersa, proksi uni keyingi tanlovdan chiqaradi. Har urinish tugaganda bandlik hisoblagichi kamayadi.

## Compare the four strategies

| Strategy | Decision on the current eligible list | State worth inspecting |
| --- | --- | --- |
| [Round robin](src/Relay/Balancing/RoundRobinStrategy.cs) | Advance a cursor and take the remainder by list length | The pool retains the cursor across requests |
| [Weighted round robin](src/Relay/Balancing/WeightedRoundRobinStrategy.cs) | Add each weight to its score, select the largest and subtract the total weight from the winner | With all workers healthy, weights 3, 2, 1 give shares of 3, 2, 1 over a full cycle |
| [Least connections](src/Relay/Balancing/LeastConnectionsStrategy.cs) | Pick the lowest active count, keeping the first node on ties | A reservation counts until the forwarding attempt finishes |
| [IP hash](src/Relay/Balancing/IpHashStrategy.cs) | Hash the remote IP and index into the ready list | The same client stays on a worker while membership and order stay stable |

## Startup and health

[Program.cs](src/Relay/Program.cs) reads settings, builds the host, prints its address and runs it. [RelayApp](src/Relay/Hosting/RelayApp.cs) configures middleware and maps the endpoint modules. [ServiceRegistration](src/Relay/Hosting/ServiceRegistration.cs) supplies one pool, journal and shared HTTP client. Both tests and the executable call `RelayApp.Build`.

- [WorkerHostManager](src/Relay/Workers/WorkerHostManager.cs) opens the three listeners. A kill stops one listener. A drain leaves it running and prevents new reservations while active attempts finish.
- [HealthCheckBackgroundService](src/Relay/Health/HealthCheckBackgroundService.cs) probes immediately and then once a second by default. Each probe has a 750 ms timeout. [NodeStateManager](src/Relay/Health/NodeStateManager.cs) requires two consecutive successes or failures by default. An opposite observation breaks the streak. A change resets the weighted scheduling score.
- [TrafficControl](src/Relay/Traffic/TrafficControl.cs) starts with zero permits. [TrafficGenerator](src/Relay/Traffic/TrafficGenerator.cs) waits for explicit start and initial readiness. The burst endpoint sends only the requested batch. Probes and metric samples never create journeys.

**UZ** — Dastur ishga tushganda faqat sog'liq tekshiruvi ishlaydi, mijoz trafigi nol. `drain` yangi ishni to'xtatadi, boshlangan so'rovlar esa tugashi mumkin.

## Read a real trace

From the repository root, run `.\start.cmd`. Wait for all three workers to become healthy. In a second PowerShell window run the following.

```powershell
$base = 'http://127.0.0.1:5080'
$body = @{ requestId = 'lesson-1'; delayMs = 25; failOnce = $true } | ConvertTo-Json
$receipt = Invoke-RestMethod -Method Post -Uri "$base/api/journey/send" -ContentType 'application/json' -Body $body
$trace = Invoke-RestMethod "$base/api/logs?requestId=lesson-1&journeyId=$($receipt.journeyId)"
$trace | Format-Table seq, hopIndex, kind, node, status, attempt, latencyMs
```

Look for `WorkerFailed` with 503, `RetryExcluded`, a different worker on attempt 2 and a final 200. Compare `hopIndex`, which counts only this journey, with `seq`, which can skip numbers as other requests and probes arrive. To exercise the timeout path, send `GET /work?delayMs=4000` with the default three-second deadline. Two timed-out attempts take about six seconds and return 504. A stopped listener instead produces 502. A client cancellation stops retries.

## HTTP and telemetry contracts

| Method and route | Handler and purpose |
| --- | --- |
| `GET /work`, `GET /fail` | ProxyEndpoints forwards both through the selected strategy |
| `POST /api/journey/send` | JourneyEndpoints returns the request ID, journey ID, status, sequence bounds and response |
| `GET /api/state`, `POST /api/session/reset` | SessionEndpoints exposes the dashboard snapshot and starts a new session |
| `GET /api/logs` | LogEndpoints accepts requestId, journeyId, kind, limit and session |
| `GET /api/events` | WebSocketEndpoints upgrades the connection for live frames and replay |
| `POST /api/traffic/config`, `/api/traffic/start`, `/api/traffic/stop`, `/api/traffic/burst` | ControlEndpoints changes settings or dispatches traffic |
| `POST /api/nodes/{id}/{action}` | ControlEndpoints accepts kill, revive, drain and resume |
| Worker `GET /health`, `GET /work`, `GET /fail` | WorkerEndpoints serves these paths independently on each worker port |

The journal retains 8,192 recent events and up to 2,000 journey hops for the current session. A reset stops scheduled generation and advances the session baseline. Late hops still go to disk under their original session. Log files roll daily or at 4 MiB under `logs/lb-*.json`, with eight files retained. Successful monitor probes stay in the files. `RELAY_VERBOSE_PROBES=true` also prints them.

A WebSocket frame carries `events`, `state`, `gap` and an optional `replay`. A gap means the subscriber fell behind the recent event buffer. Replay uses a message containing `type = replay`, `ticket`, `requestId` and `journeyId`. The reply carries the same ticket and persisted hops. The socket has one sender so live frames and replay replies cannot write concurrently.

**UZ** — Seansni yangilash jurnalni o'chirmaydi. Takroriy ko'rishda saqlangan bosqichlar o'qiladi, yangi HTTP so'rovi yuborilmaydi.

## Backend file tree

All C# types share the `Relay` namespace. The folders separate responsibilities within a single project. The existing names `Node`, `Algorithm` and `Entry` represent the backend node, load balancing algorithm and persisted event. Generated build directories are omitted.

```text
src/Relay/
├── Program.cs
├── Relay.csproj
├── Api/
│   ├── ControlEndpoints.cs
│   ├── JourneyEndpoints.cs
│   ├── LogEndpoints.cs
│   ├── ProxyEndpoints.cs
│   ├── SessionEndpoints.cs
│   └── WebSocketEndpoints.cs
├── Balancing/
│   ├── ILoadBalancingStrategy.cs
│   ├── IpHashStrategy.cs
│   ├── LeastConnectionsStrategy.cs
│   ├── LoadBalancerSelector.cs
│   ├── Pool.cs
│   ├── RoundRobinStrategy.cs
│   └── WeightedRoundRobinStrategy.cs
├── Domain/
│   ├── Algorithm.cs
│   ├── Change.cs
│   ├── Dispatch.cs
│   ├── Entry.cs
│   ├── Node.cs
│   ├── ProxyRequestContext.cs
│   ├── Sample.cs
│   ├── Selection.cs
│   └── TrafficConfig.cs
├── Health/
│   ├── HealthCheckBackgroundService.cs
│   ├── HealthProbeClient.cs
│   └── NodeStateManager.cs
├── Hosting/
│   ├── RelayApp.cs
│   ├── ServiceRegistration.cs
│   └── Settings.cs
├── Observability/
│   ├── DashboardState.cs
│   ├── Journal.cs
│   ├── Journey.cs
│   ├── JourneyEventLogger.cs
│   ├── LogFileReader.cs
│   ├── Metrics.cs
│   ├── Sampler.cs
│   ├── SessionState.cs
│   └── TelemetryBroadcaster.cs
├── Properties/
│   └── launchSettings.json
├── Proxy/
│   ├── CorrelatedHttpClient.cs
│   ├── FailoverPolicy.cs
│   ├── ProxyForwarder.cs
│   ├── RequestHeaderMapper.cs
│   ├── RequestIds.cs
│   └── ReverseProxyService.cs
├── Traffic/
│   ├── JourneyDispatcher.cs
│   ├── TrafficControl.cs
│   └── TrafficGenerator.cs
└── Workers/
    ├── WorkerEndpoints.cs
    └── WorkerHostManager.cs
```
