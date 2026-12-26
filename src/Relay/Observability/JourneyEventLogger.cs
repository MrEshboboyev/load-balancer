// EN: Serilog writes one JSON line to rolling files and optionally mirrors it to the console.
// UZ: Serilog har hodisani faylga bitta JSON satri qilib yozadi va zarur bo'lsa konsolga chiqaradi.
using Relay.Domain;
using Serilog;
using Serilog.Events;

namespace Relay.Observability;

internal sealed class JourneyEventLogger : IDisposable
{
    // EN: The journal owns this sink for the lifetime of the gateway.
    // UZ: Gateway ishlagan vaqt davomida yozish vositasini Journal boshqaradi.
    private readonly Serilog.Core.Logger logger;

    // EN: Roll daily or at 4 MiB and retain eight files, including successful probes.
    // UZ: Fayl har kuni yoki 4 MiB ga yetganda yangilanadi. Oxirgi sakkizta faylda muvaffaqiyatli tekshiruvlar ham saqlanadi.
    public JourneyEventLogger(string directory, bool console, bool verboseProbes)
    {
        const string template = "{Message:lj}{NewLine}";
        var config = new LoggerConfiguration().MinimumLevel.Debug().WriteTo.File(Path.Combine(directory, "lb-.json"),
            outputTemplate: template, rollingInterval: RollingInterval.Day,
            rollOnFileSizeLimit: true, fileSizeLimitBytes: 4_194_304, retainedFileCountLimit: 8);

        // EN: Filter debug only at the console sink so the file stays complete.
        // UZ: Fayl to'liq saqlanishi uchun Debug darajasini faqat konsolda filtrlaymiz.
        if (console)
            config.WriteTo.Console(outputTemplate: template,
                restrictedToMinimumLevel: verboseProbes ? LogEventLevel.Debug : LogEventLevel.Information);

        logger = config.CreateLogger();
    }

    // EN: Use literal formatting so Serilog does not quote or escape already serialized JSON.
    // UZ: Tayyor JSON qayta qo'shtirnoqqa olinmasligi uchun satrni o'z holicha yozamiz.
    public void Write(Entry entry, string line)
    {
        var routine = entry is { Kind: "Probe", Source: "monitor", Status: 200 };
        logger.Write(routine ? LogEventLevel.Debug : LogEventLevel.Information, "{Json:l}", line);
    }

    // EN: Flush and release the active log file at shutdown.
    // UZ: Dastur to'xtaganda qolgan yozuvlarni saqlab, faylni yopamiz.
    public void Dispose() => logger.Dispose();
}
