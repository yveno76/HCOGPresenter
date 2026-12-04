using System.Globalization;
using System.Text;

namespace CueScreens;

/// RTF to plain words and the look of the first of them. Reads damaged files as far as they go.
public class Rtf
{
    record struct Look(int Font, double Size, bool Bold, bool Italic, int Color, bool Raised, bool Shadow, double Stroke, int StrokeColor, string Align, int SkipAfterUnicode, bool Skip);

    readonly Dictionary<int, (string Name, int Charset)> fonts = [];
    readonly List<RGBA?> colors = [];
    readonly List<(string Text, Look Look)> runs = [];
    int codePage = 1252;

    static Rtf() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// The words as stored, one character per line break, so positions counted in them still fit.
    public string Raw => string.Concat(runs.Select(r => r.Text));

    public Rtf(byte[] data)
    {
        var s = Encoding.Latin1.GetString(data);
        var bytes = new List<byte>();
        var now = new Look(0, 12, false, false, 0, false, false, 0, 0, "leading", 1, false);
        var stack = new Stack<(Look Look, string Table)>();
        string table = "";
        int fontAt = 0, ignore = 0;
        double? r = null, g = null, b = null;

        void Put(string t)
        {
            if (t == "") return;
            if (table == "font") { var f = fonts.GetValueOrDefault(fontAt, ("", 0)); fonts[fontAt] = (f.Item1 + t, f.Item2); return; }
            if (table == "color")
            {
                foreach (var c in t.Where(c => c == ';')) { colors.Add(r == null && g == null && b == null ? null : new((r ?? 0) / 255, (g ?? 0) / 255, (b ?? 0) / 255)); r = g = b = null; }
                return;
            }
            if (!now.Skip) runs.Add((t, now));
        }
        void Flush()
        {
            if (bytes.Count == 0) return;
            int page = fonts.GetValueOrDefault(now.Font).Charset switch
            { 128 => 932, 129 => 949, 134 => 936, 136 => 950, 161 => 1253, 162 => 1254, 177 => 1255, 178 => 1256, 186 => 1257, 204 => 1251, 222 => 874, 238 => 1250, _ => codePage };
            string t;
            try { t = Encoding.GetEncoding(page).GetString([.. bytes]); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException) { t = Encoding.Latin1.GetString([.. bytes]); }
            bytes.Clear();
            Put(t);
        }
        void Char(byte c) { if (ignore > 0) ignore--; else bytes.Add(c); }

        for (int i = 0; i < s.Length;)
        {
            char c = s[i++];
            if (c is '\r' or '\n' or '\0') continue;
            if (c == '{') { Flush(); ignore = 0; stack.Push((now, table)); continue; }
            if (c == '}')
            {
                Flush(); ignore = 0;
                if (stack.Count == 0) break;
                (now, table) = stack.Pop();
                if (stack.Count == 0) break;
                continue;
            }
            if (c != '\\') { Char((byte)c); continue; }
            if (i >= s.Length) break;
            char n = s[i];
            if (!char.IsAsciiLetter(n))
            {
                i++;
                switch (n)
                {
                    case '\'':
                        if (i + 2 <= s.Length && byte.TryParse(s.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex)) { Char(hex); i += 2; }
                        break;
                    case '\\' or '{' or '}': Char((byte)n); break;
                    case '\r' or '\n': Flush(); Put("\n"); if (n == '\r' && i < s.Length && s[i] == '\n') i++; break;
                    case '~': Flush(); Put("\u00A0"); break;
                    case '_': Char((byte)'-'); break;
                    case '*': now.Skip = true; table = "other"; break;
                }
                continue;
            }
            int start = i;
            while (i < s.Length && char.IsAsciiLetter(s[i])) i++;
            var word = s[start..i];
            start = i;
            if (i < s.Length && s[i] == '-') i++;
            while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
            int? arg = int.TryParse(s.AsSpan(start, i - start), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : null;
            if (i < s.Length && s[i] == ' ') i++;
            bool on = arg != 0;
            if (word != "u") { Flush(); ignore = 0; }
            switch (word)
            {
                case "ansicpg": if (arg is > 0) codePage = v; break;
                case "fonttbl": table = "font"; now.Skip = true; break;
                case "colortbl": table = "color"; now.Skip = true; break;
                case "stylesheet" or "info" or "pict" or "header" or "footer" or "object" or "listtable" or "listtext": table = "other"; now.Skip = true; break;
                case "f": if (table == "font") fontAt = v; else now.Font = v; break;
                case "fcharset": if (table == "font") fonts[fontAt] = (fonts.GetValueOrDefault(fontAt).Name ?? "", v); break;
                case "red": r = v; break;
                case "green": g = v; break;
                case "blue": b = v; break;
                case "plain": now = now with { Font = 0, Size = 12, Bold = false, Italic = false, Color = 0, Raised = false, Shadow = false, Stroke = 0 }; break;
                case "pard": now.Align = "leading"; break;
                case "ql" or "qj": now.Align = "leading"; break;
                case "qc": now.Align = "center"; break;
                case "qr": now.Align = "trailing"; break;
                case "fs": now.Size = (arg ?? 24) / 2.0; break;
                case "b": now.Bold = on; break;
                case "i": now.Italic = on; break;
                case "cf": now.Color = v; break;
                case "super" or "up": now.Raised = on; break;
                case "nosupersub" or "sub" or "dn": now.Raised = false; break;
                case "shad": now.Shadow = on; break;
                case "strokewidth": now.Stroke = Math.Abs(v) / 20.0; break;
                case "strokec": now.StrokeColor = v; break;
                case "uc": now.SkipAfterUnicode = Math.Max(0, v); break;
                case "par" or "line": Put("\n"); break;
                case "tab": Put("\t"); break;
                case "emdash": Put("—"); break;
                case "endash": Put("–"); break;
                case "lquote": Put("‘"); break;
                case "rquote": Put("’"); break;
                case "ldblquote": Put("“"); break;
                case "rdblquote": Put("”"); break;
                case "bullet": Put("•"); break;
                case "u":
                    Flush();
                    Put(((char)(ushort)(v < 0 ? v + 65536 : v)).ToString());
                    ignore = now.SkipAfterUnicode;                      // the plain letters for readers without Unicode
                    break;
            }
        }
        Flush();
    }

    /// The words. A raised verse number ("1James") gets a space after it, since the raising is lost.
    public string Text
    {
        get
        {
            var o = new StringBuilder();
            for (int i = 0; i < runs.Count; i++)
            {
                o.Append(runs[i].Text);
                if (runs[i].Look.Raised && runs[i].Text.All(c => char.IsDigit(c) || c is ':' or '-') && i + 1 < runs.Count && !runs[i + 1].Look.Raised && !char.IsWhiteSpace(runs[i + 1].Text[0])) o.Append(' ');
            }
            return Clean(o.ToString());
        }
    }

    /// Without the invisible marks left at chord anchors, and with each line trimmed.
    public static string Clean(string s)
    {
        s = string.Concat(s.Where(c => c is not ('\uFFFC' or '\u200B' or '\u200C' or '\u200D' or '\uFEFF')));
        return string.Join("\n", s.ReplaceLineEndings("\n").Replace('\u2028', '\n').Replace('\u2029', '\n').Replace('\u00A0', ' ').Split('\n').Select(l => l.Trim())).Trim();
    }

    /// The look of the first words; `scale` takes its sizes to the 1920 by 1080 canvas.
    public TextStyle? Style(double scale)
    {
        if (runs.Count == 0) return null;
        var l = runs.FirstOrDefault(r => r.Text.Trim() != "", runs[0]).Look;
        RGBA? Color(int i) => colors.ElementAtOrDefault(i);
        var font = fonts.GetValueOrDefault(l.Font).Name?.TrimEnd(';').Trim() ?? "";
        double size = Math.Max(8, Math.Round(l.Size * scale));
        return new()
        {
            Font = font == "" ? "Segoe UI" : font, Size = size, Italic = l.Italic, Weight = l.Bold ? 700 : Weight(font), HAlign = l.Align, Shadow = l.Shadow,
            Color = Color(l.Color) ?? RGBA.Black, Outline = l.Stroke * size / 100, OutlineColor = Color(l.StrokeColor) ?? RGBA.Black, LineSpacing = 0,
        };
    }

    public static int Weight(string fontName)
    {
        var n = fontName.ToLowerInvariant();
        foreach (var (k, w) in new[] { ("thin", 100), ("extralight", 200), ("ultralight", 200), ("light", 300), ("medium", 500), ("semibold", 600), ("demibold", 600),
                     ("extrabold", 800), ("ultrabold", 800), ("heavy", 900), ("black", 900), ("bold", 700) })
            if (n.Contains(k)) return w;
        return 400;
    }
}
