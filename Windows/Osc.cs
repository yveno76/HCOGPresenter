using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CueScreens;

/// One OSC 1.0 message. An argument is an int, long, float, double, string, bool, byte[] or null.
public record OscMessage(string Address, List<object?> Args)
{
    /// Every message in a packet, with bundles opened out in order. From damaged ones, what could be read.
    public static List<OscMessage> Read(ReadOnlySpan<byte> b, int depth = 0)
    {
        var all = new List<OscMessage>();
        if (depth > 7) return all;
        if (b.StartsWith("#bundle\0"u8))
        {
            for (int at = 16; at + 4 <= b.Length;)                                      // past the name and the time
            {
                int size = BinaryPrimitives.ReadInt32BigEndian(b[at..]);
                at += 4;
                if (size <= 0 || size > b.Length - at) break;
                all.AddRange(Read(b.Slice(at, size), depth + 1));
                at += size;
            }
            return all;
        }
        int i = 0;
        if (Text(b, ref i) is not { } address || !address.StartsWith('/')) return all;
        var args = new List<object?>();
        all.Add(new(address, args));
        if (Text(b, ref i) is not { } kinds || !kinds.StartsWith(',')) return all;      // old senders leave these out
        foreach (char k in kinds.AsSpan(1))
        {
            int need = k switch { 'i' or 'f' or 'c' or 'r' or 'm' or 'b' => 4, 'h' or 't' or 'd' => 8, _ => 0 };
            if (i > b.Length - need) return all;
            var v = b[i..];
            i += need;
            switch (k)
            {
                case 'i' or 'r' or 'm': args.Add(BinaryPrimitives.ReadInt32BigEndian(v)); break;
                case 'f': args.Add(BinaryPrimitives.ReadSingleBigEndian(v)); break;
                case 'h' or 't': args.Add(BinaryPrimitives.ReadInt64BigEndian(v)); break;
                case 'd': args.Add(BinaryPrimitives.ReadDoubleBigEndian(v)); break;
                case 'c': args.Add(Rune.TryCreate(BinaryPrimitives.ReadInt32BigEndian(v), out var rune) ? rune.ToString() : " "); break;
                case 's' or 'S': if (Text(b, ref i) is { } s) args.Add(s); else return all; break;
                case 'b':
                    int n = BinaryPrimitives.ReadInt32BigEndian(v);
                    if (n < 0 || n > b.Length - i) return all;
                    args.Add(b.Slice(i, n).ToArray());
                    i = Math.Min(b.Length, i + (n + 3) / 4 * 4);
                    break;
                case 'T': args.Add(true); break;
                case 'F': args.Add(false); break;
                case 'N' or 'I': args.Add(null); break;
            }
        }
        return all;
    }

    static string? Text(ReadOnlySpan<byte> b, ref int i)
    {
        if (i >= b.Length) return null;
        int n = b[i..].IndexOf((byte)0);
        if (n < 0) return null;
        var s = Encoding.UTF8.GetString(b.Slice(i, n));
        i = Math.Min(b.Length, i + (n + 4) / 4 * 4);
        return s;
    }

    /// The message as it goes over the network. Text that reads as a number is sent as one.
    public static byte[] Write(string address, IEnumerable<string> args)
    {
        var kinds = ",";
        var values = new List<byte>();
        static byte[] Padded(string s) { var b = Encoding.UTF8.GetBytes(s); Array.Resize(ref b, (b.Length + 4) / 4 * 4); return b; }
        foreach (var a in args)
        {
            var n = new byte[4];
            if (int.TryParse(a, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int i)) { kinds += "i"; BinaryPrimitives.WriteInt32BigEndian(n, i); }
            else if (a != "" && (char.IsAsciiDigit(a[0]) || a[0] is '-' or '+' or '.') && float.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && float.IsFinite(f)) { kinds += "f"; BinaryPrimitives.WriteSingleBigEndian(n, f); }
            else { kinds += "s"; n = Padded(a); }
            values.AddRange(n);
        }
        return [.. Padded(address.StartsWith('/') ? address : "/" + address), .. Padded(kinds), .. values];
    }

    static double? Number(object? a) => a switch { int v => v, long v => v, float v => v, double v => v, bool v => v ? 1 : 0, _ => null };
    static string Say(object? a) => a switch { string s => s, _ => Number(a)?.ToString(CultureInfo.InvariantCulture) ?? "" };

    /// Buttons send 1 when pressed and 0 when let go.
    public bool Released => Args.Count > 0 && Args.All(a => Number(a) == 0);

    /// The text commands it could mean, best first: /look/Worship is "look Worship", and /slide with 3 is "slide 3".
    public List<string> Commands()
    {
        var parts = Address.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToList();
        if (parts.Count > 0 && parts[0].ToLowerInvariant() is "cuescreens" or "cuescreen" or "screen" or "presenter") parts.RemoveAt(0);
        if (parts.Count == 0) return [];
        var alone = string.Join(' ', parts);
        var with = (alone + " " + string.Join(' ', Args.Select(Say).Where(s => s != ""))).Trim();
        // A touch surface's button sends the decimal 1.0, which is a press and not part of a name.
        List<string> all = Args is [1f] && parts.Count > 1 ? [alone, with] : [with, alone];
        return [.. all.Concat(all.Select(s => s.Replace('_', ' '))).Distinct()];
    }
}
