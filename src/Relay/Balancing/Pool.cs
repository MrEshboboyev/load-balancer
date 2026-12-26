// EN: Pool owns the atomic boundary between health changes and reservations.
// UZ: Pool tugun holatini o'zgartirish va uni band qilish amallarini bir-biridan himoyalaydi.
using Relay.Domain;
using Relay.Health;

namespace Relay.Balancing;

public sealed class Pool(Node[] nodes, int unhealthyAfter, int healthyAfter)
{
    // EN: One short lock protects node counters, policy state and snapshots across concurrent requests.
    // UZ: Bitta qisqa qulf parallel so'rovlarda hisoblagichlar, strategiya holati va kuzatuv ma'lumotlarini himoya qiladi.
    private readonly object gate = new();
    private readonly LoadBalancerSelector selector = new();
    private readonly NodeStateManager health = new(unhealthyAfter, healthyAfter);

    // EN: Stable membership preserves tie order and IP routing across requests.
    // UZ: Doimiy tartib teng natijalarda tanlov va IP bo'yicha yo'naltirishni saqlaydi.
    public Node[] Nodes { get; } = nodes;

    // EN: Filter, choose and reserve together so two callers cannot act on stale load data.
    // UZ: Ikki so'rov eski bandlikka tayanmasligi uchun saralash, tanlash va band qilishni birga bajaramiz.
    public Selection? Acquire(Algorithm algorithm, string ip, Node? exclude = null, Node? testTarget = null)
    {
        lock (gate)
        {
            // EN: A pinned test can reach a stopped port. Never bypass a drain or retry exclusion.
            // UZ: Sinov uchun yopiq portni tanlash mumkin. Qabulni to'xtatgan yoki chiqarilgan tugunni tanlamaymiz.
            var ready = Nodes.Where(n => !n.Draining && n != exclude &&
                (testTarget == null ? n.Healthy : n == testTarget)).ToArray();
            if (ready.Length == 0)
                return null;

            // EN: Capture active counts after the reservation so the log includes this attempt.
            // UZ: Jurnaldagi bandlikka joriy urinish ham kirishi uchun avval hisoblagichni oshiramiz.
            var node = selector.Choose(algorithm, ready, ip);
            node.Active++;
            node.Routed++;
            return new(node, Nodes.ToDictionary(n => n.Id, n => n.Active));
        }
    }

    // EN: Every reservation ends here, including cancellations and transport failures.
    // UZ: Har bir bandlik, hatto bekor qilish va tarmoq xatosida ham, shu yerda tugaydi.
    public void Release(Node node)
    {
        lock (gate) node.Active--;
    }

    // EN: Commit a probe result between selections, never midway through one.
    // UZ: Tekshiruv natijasini tanlov o'rtasida emas, tanlovlar orasida qo'llaymiz.
    public string? Probe(Node node, bool ok)
    {
        lock (gate) return health.Observe(node, ok);
    }

    // EN: Block new reservations without canceling work already assigned.
    // UZ: Avvalgi ishni uzmasdan yangi so'rovlarni qabul qilishni to'xtatamiz.
    public void Drain(Node node, bool drain)
    {
        lock (gate) node.Draining = drain;
    }

    // EN: Copy the routing state before serialization. Listener status and probe health may differ.
    // UZ: Yozishdan oldin holatni nusxalaymiz. Port ishlashi va tekshiruv xulosasi farq qilishi mumkin.
    public object Snapshot(Func<Node, bool> isRunning)
    {
        lock (gate)
            return Nodes.Select(n => new
            {
                n.Id,
                n.Port,
                n.Weight,
                n.Active,
                n.Routed,
                n.Status,
                running = isRunning(n),
                n.Draining,
                n.Healthy
            }).ToArray();
    }
}
