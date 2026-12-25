namespace Relay;

public enum Algorithm { RoundRobin, WeightedRoundRobin, LeastConnections, IpHash }

public sealed class Node(string id, int port, int weight)
{
    public string Id { get; } = id;
    public int Port { get; } = port;
    public int Weight { get; } = weight;
    public string Url => $"http://127.0.0.1:{Port}";
    internal int Score, Successes, Failures, Active;
    internal bool Healthy, Draining, Checked;
    internal long Routed;
    internal string Status => Draining ? "Draining" : !Checked ? "Starting" : Healthy ? "Healthy" : "Unhealthy";
}

public record Selection(Node Node, Dictionary<string, int> Connections);

public sealed class Pool(Node[] nodes, int unhealthyAfter, int healthyAfter)
{
    readonly object gate = new();
    uint cursor;
    public Node[] Nodes { get; } = nodes;

    public Selection? Acquire(Algorithm algorithm, string ip, Node? exclude = null, Node? testTarget = null)
    {
        lock (gate)
        {
            // Explicit first-attempt tests may exercise a stopped listener. Never bypass a drain.
            var ready = Nodes.Where(n => !n.Draining && n != exclude &&
                (testTarget == null ? n.Healthy : n == testTarget)).ToArray();
            if (ready.Length == 0) return null;
            var node = algorithm switch
            {
                Algorithm.RoundRobin => ready[cursor++ % ready.Length],
                Algorithm.WeightedRoundRobin => Weighted(ready),
                Algorithm.LeastConnections => ready.MinBy(n => n.Active)!,
                Algorithm.IpHash => ready[Hash(ip) % ready.Length],
                _ => throw new ArgumentOutOfRangeException(nameof(algorithm))
            };
            node.Active++;
            node.Routed++;
            return new(node, Nodes.ToDictionary(n => n.Id, n => n.Active));
        }
    }

    // Smooth weighted round robin spreads heavier nodes across the cycle.
    static Node Weighted(Node[] ready)
    {
        foreach (var node in ready) node.Score += node.Weight;
        var winner = ready.MaxBy(n => n.Score)!;
        winner.Score -= ready.Sum(n => n.Weight);
        return winner;
    }

    static uint Hash(string ip)
    {
        uint hash = 2166136261;
        foreach (var c in ip) hash = unchecked((hash ^ c) * 16777619);
        return hash;
    }

    public void Release(Node node) { lock (gate) node.Active--; }

    public string? Probe(Node node, bool ok)
    {
        lock (gate)
        {
            node.Successes = ok ? Math.Min(healthyAfter, node.Successes + 1) : 0;
            node.Failures = ok ? 0 : Math.Min(unhealthyAfter, node.Failures + 1);
            if (node.Failures < unhealthyAfter && node.Successes < healthyAfter)
                return null;
            if (node.Checked && node.Healthy == ok) return null;
            node.Checked = true;
            node.Healthy = ok;
            node.Score = 0;
            return ok ? "Healthy" : "Unhealthy";
        }
    }

    public void Drain(Node node, bool drain)
    {
        lock (gate) node.Draining = drain;
    }

    public object Snapshot(Workers workers)
    {
        lock (gate)
            return Nodes.Select(n => new {
                n.Id, n.Port, n.Weight, n.Active, n.Routed, n.Status,
                running = workers.IsRunning(n), n.Draining, n.Healthy
            }).ToArray();
    }
}
