// EN: A node represents one worker. Pool coordinates all changes to its routing state.
// UZ: Tugun bitta ishchi serverni ifodalaydi. Yo'naltirish holatidagi o'zgarishlarni Pool boshqaradi.
namespace Relay.Domain;

public sealed class Node(string id, int port, int weight)
{
    // EN: Keep a stable name for logs and a separate address for the Kestrel listener.
    // UZ: Jurnalda nom o'zgarmaydi, Kestrel esa alohida manzilda so'rov kutadi.
    public string Id { get; } = id;
    public int Port { get; } = port;
    public string Url => $"http://127.0.0.1:{Port}";

    // EN: Weight is the configured share. Score carries unused credit between selections.
    // UZ: Vazn belgilangan ulushni, Score esa keyingi tanlovga qolgan ulushni bildiradi.
    public int Weight { get; } = weight;
    internal int Score;

    // EN: Active counts unfinished attempts. Routed counts every reservation since startup.
    // UZ: Active tugamagan urinishlarni, Routed ishga tushgandan beri barcha tanlovlarni sanaydi.
    internal int Active;
    internal long Routed;

    // EN: Count consecutive probe results. Checked separates a new node from a confirmed failure.
    // UZ: Ketma-ket tekshiruvlarni sanaymiz. Checked yangi tugunni nosozligi tasdiqlangan tugundan ajratadi.
    internal int Successes;
    internal int Failures;
    internal bool Checked;
    internal bool Healthy;

    // EN: An operator can drain even a healthy node without terminating ongoing work.
    // UZ: Operator sog'lom tugunda ham joriy ishlarni uzmasdan yangi so'rovlarni to'xtata oladi.
    internal bool Draining;
    internal string Status => Draining ? "Draining" : !Checked ? "Starting" : Healthy ? "Healthy" : "Unhealthy";
}
