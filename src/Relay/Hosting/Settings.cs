// EN: Bind the existing environment variables to gateway, worker and health settings.
// UZ: Muhit o'zgaruvchilarini proksi, ishchi va tekshiruv sozlamalariga bog'laymiz.
namespace Relay.Hosting;

public record Settings(
    // EN: Resolve static files and logs relative to the startup directory.
    // UZ: Statik fayllar va jurnallarni ishga tushirish katalogidan izlaymiz.
    string Root,
    int Port = 5080,
    int FirstWorker = 5101,
    // EN: Probe frequency and consecutive results control how quickly routing changes.
    // UZ: Tekshiruv davri va ketma-ket natijalar yo'naltirish qachon o'zgarishini belgilaydi.
    int ProbeMs = 1000,
    int UnhealthyAfter = 2,
    int HealthyAfter = 2,
    // EN: The deadline applies to each upstream attempt. Console filters never disable the file sink.
    // UZ: Muddat har bir urinishga tegishli. Konsol filtri faylga yozishni o'chirmaydi.
    int TimeoutMs = 3000,
    bool ConsoleLog = true,
    bool VerboseProbes = false)
{
    // EN: Both the gateway and the internal clients use this loopback address.
    // UZ: Proksi va ichki mijozlar bir xil mahalliy manzildan foydalanadi.
    public string Url => $"http://127.0.0.1:{Port}";

    // EN: Read once at startup. Tests can supply a separate root and isolated ports.
    // UZ: Ishga tushishda bir marta o'qiymiz. Testlar alohida katalog va portlarni bera oladi.
    public static Settings FromEnvironment() => new(
        Directory.GetCurrentDirectory(),
        Port: ReadPort("RELAY_PORT", 5080),
        FirstWorker: ReadPort("RELAY_FIRST_WORKER", 5101),
        VerboseProbes: bool.TryParse(Environment.GetEnvironmentVariable("RELAY_VERBOSE_PROBES"), out var verbose) && verbose,
        UnhealthyAfter: ReadThreshold("UNHEALTHY_AFTER"),
        HealthyAfter: ReadThreshold("HEALTHY_AFTER"));

    // EN: Require a positive streak length. Fall back to two observations.
    // UZ: Ketma-ket natijalar soni musbat bo'lishi kerak. Aks holda ikkita natija kutamiz.
    private static int ReadThreshold(string name) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out var n) && n > 0 ? n : 2;

    // EN: Leave room for three consecutive worker ports.
    // UZ: Ketma-ket uchta ishchi portiga joy qoldiramiz.
    private static int ReadPort(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out var n) && n is > 0 and <= 65533 ? n : fallback;
}
