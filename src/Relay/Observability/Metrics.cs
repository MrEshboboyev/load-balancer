// EN: Collect gateway request statistics separately from per-worker attempt counts.
// UZ: Gateway so'rovlari statistikasini ishchi urinishlaridan alohida yig'amiz.
using Relay.Domain;
using System.Diagnostics;

namespace Relay.Observability;

public sealed class Metrics
{
    // EN: One lock protects the rolling history, cumulative totals and previous arrival count.
    // UZ: Tarix, jami qiymatlar va oldingi so'rovlar sonini bitta qulf himoya qiladi.
    private readonly Queue<Sample> samples = new();
    private long total;
    private long completed;
    private long failed;
    private long last;

    // EN: Sum completed durations for the cumulative mean.
    // UZ: O'rtacha vaqt uchun tugagan so'rovlar davomiyligini yig'amiz.
    private double latency;

    // EN: Use the same millisecond precision for probes and journeys.
    // UZ: Tekshiruv va safarlar vaqtini bir xil millisekund aniqligida hisoblaymiz.
    public static double Elapsed(long start) => Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 2);

    // EN: Count an arrival only once, even on failover.
    // UZ: Boshqa ishchiga o'tilsa ham kiruvchi so'rovni bir marta sanaymiz.
    public void Begin() { lock (samples) total++; }

    // EN: Use the final status and total elapsed time, including retries.
    // UZ: Yakuniy holat va qayta urinishlarni ham qamragan vaqtni olamiz.
    public void End(int status, double elapsed)
    {
        lock (samples)
        {
            completed++;
            if (status >= 400) failed++;
            latency += elapsed;
        }
    }

    // EN: Subtract the previous total for RPS. Guard averages before the first completion.
    // UZ: Soniyadagi son uchun avvalgi jamini ayiramiz. Ilk natijagacha nolga bo'lishdan saqlanamiz.
    public void Sample()
    {
        lock (samples)
        {
            samples.Enqueue(new(total, (int)(total - last), Math.Round(latency / Math.Max(completed, 1), 1),
                Math.Round(100d * failed / Math.Max(completed, 1), 2)));
            last = total;
            // EN: Bound the dashboard to the last 45 samples.
            // UZ: Panelda oxirgi 45 o'lchovni saqlaymiz.
            if (samples.Count > 45) samples.Dequeue();
        }
    }

    // EN: Copy while locked so serialization never races with a new sample.
    // UZ: Yangi o'lchov xalaqit bermasligi uchun qulf ostida nusxa olamiz.
    public Sample[] History() { lock (samples) return samples.ToArray(); }
}
