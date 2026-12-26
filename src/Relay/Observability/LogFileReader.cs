// EN: Read retained JSON lines in rotation order for historical search and replay.
// UZ: Tarixiy qidiruv va takroriy ko'rish uchun JSON satrlarini fayllar tartibida o'qiymiz.
using Relay.Domain;
using System.Text.Json;

namespace Relay.Observability;

internal sealed class LogFileReader(string directory)
{
    // EN: Keep only the requested tail. A cheap ID check skips unrelated lines before deserialization.
    // UZ: Faqat so'ralgan oxirgi satrlarni saqlaymiz. JSON ni tahlil qilishdan oldin ID ni tekshiramiz.
    public Entry[] Read(string? requestId, int limit, Func<Entry, bool> match)
    {
        var rows = new Queue<Entry>();
        var needle = requestId == null ? null : "\"requestId\":" + JsonSerializer.Serialize(requestId);
        foreach (var path in Directory.GetFiles(directory, "lb-*.json").Order(StringComparer.Ordinal))
        {
            // EN: Allow concurrent writes and rotation. A file may expire between listing and opening.
            // UZ: Yozish va fayl almashish davom etadi. Ro'yxat olingach fayl o'chib ketishi mumkin.
            using var reader = OpenRetainedFile(path);
            if (reader == null) continue;

            while (reader.ReadLine() is { } line)
            {
                if (needle != null && !line.Contains(needle, StringComparison.Ordinal)) continue;
                try
                {
                    if (JsonSerializer.Deserialize<Entry>(line, Journal.Json) is { } entry && match(entry))
                    {
                        // EN: Preserve the original line for byte-for-byte comparison in the inspector.
                        // UZ: Inspektorda aynan solishtirish uchun asl satrni saqlaymiz.
                        rows.Enqueue(entry.HopIndex == null ? entry : entry with { RawLine = line });
                        if (rows.Count > limit) rows.Dequeue();
                    }
                }
                // EN: Skip an incomplete line if the writer is still flushing it.
                // UZ: Yozuvchi satrni tugatmagan bo'lsa, hozircha o'tkazib yuboramiz.
                catch (JsonException) { continue; }
            }
        }
        return rows.ToArray();
    }

    // EN: A retention cleanup can remove a listed file. Other I/O errors should remain visible.
    // UZ: Eski yozuvlar tozalanganda ro'yxatdagi fayl o'chishi mumkin. Boshqa o'qish xatolarini yashirmaymiz.
    private static StreamReader? OpenRetainedFile(string path)
    {
        try
        {
            return new StreamReader(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}
