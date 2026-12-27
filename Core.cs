// SPDX-License-Identifier: Apache-2.0
// OSに依存しない処理 (時刻・範囲・SRTの解析、色変換)
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VTool;

public sealed class ToolException(string message) : Exception(message);

public readonly record struct Region(int X, int Y, int Width, int Height)
{
    /// <summary>H.264は偶数サイズが必要なので、端数を切り捨てる</summary>
    public Region Even() => this with { Width = Width & ~1, Height = Height & ~1 };

    public static Region Parse(string s)
    {
        var m = Regex.Match(s, @"^(-?\d{1,6}),(-?\d{1,6}),(\d{1,6}),(\d{1,6})$");
        if (!m.Success) throw new ToolException("範囲は X,Y,幅,高さ で指定してください (例: 100,200,1280,720)");
        int N(int i) => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
        return new Region(N(1), N(2), N(3), N(4)).Even();
    }
}

public sealed record Cue(TimeSpan Start, TimeSpan End, string Text);

public static class Core
{
    /// <summary>90 / 1:30 / 0:01:30.5 を時間に変換</summary>
    public static TimeSpan ParseTime(string s)
    {
        if (!Regex.IsMatch(s, @"^(\d{1,6}:){0,2}\d{1,6}(\.\d+)?$"))
            throw new ToolException($"時刻の形式が不正です: {s} (例: 90, 1:30, 0:01:30.5)");
        double total = 0;
        foreach (var part in s.Split(':'))
            total = total * 60 + double.Parse(part, CultureInfo.InvariantCulture);
        return TimeSpan.FromSeconds(total);
    }

    /// <summary>red などの名前か FF0000 / #FF0000 を色に変換</summary>
    public static (byte R, byte G, byte B) ParseColor(string s)
    {
        int rgb = s.ToLowerInvariant() switch
        {
            "red" => 0xFF0000, "orange" => 0xFF8C00, "yellow" => 0xFFD700, "green" => 0x00C000, "blue" => 0x1E90FF,
            "purple" => 0xA040FF, "pink" => 0xFF60B0, "white" => 0xFFFFFF, "black" => 0x000000,
            _ => Regex.IsMatch(s, "^#?[0-9a-fA-F]{6}$")
                ? int.Parse(s.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : throw new ToolException($"色の形式が不正です: {s} (例: red, FF0000。名前は red orange yellow green blue purple pink white black)"),
        };
        return ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    /// <summary>UTF-8として読めなければShift_JISとして読む</summary>
    public static string Decode(byte[] bytes)
    {
        try
        {
            if (bytes is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932).GetString(bytes);
        }
    }

    public static List<Cue> ParseSrt(string text)
    {
        const string T = @"(\d+):(\d{2}):(\d{2})[,.](\d{1,3})";
        var cues = new List<Cue>();
        foreach (var block in Regex.Split(text.Replace("\r\n", "\n").Replace('\r', '\n'), @"\n[ \t]*\n"))
        {
            var lines = block.Trim('\n').Split('\n');
            int at = Array.FindIndex(lines, l => l.Contains("-->"));
            if (at < 0) continue;
            var m = Regex.Match(lines[at], $@"^\s*{T}\s*-->\s*{T}");
            if (!m.Success) throw new ToolException($"字幕の時刻を読めません: {lines[at]}");
            TimeSpan At(int g) => new(0, int.Parse(m.Groups[g].Value), int.Parse(m.Groups[g + 1].Value),
                int.Parse(m.Groups[g + 2].Value), int.Parse(m.Groups[g + 3].Value.PadRight(3, '0')));
            var body = Regex.Replace(string.Join("\n", lines[(at + 1)..]), @"</?[a-zA-Z][^>]*>|\{\\[^}]*\}", "").Trim();
            if (body.Length > 0 && At(5) > At(1)) cues.Add(new Cue(At(1), At(5), body));
        }
        if (cues.Count == 0) throw new ToolException("字幕が見つかりません。SRT形式か確認してください。");
        return [.. cues.OrderBy(c => c.Start)];
    }

    /// <summary>分割位置から各区間を作る</summary>
    public static List<(TimeSpan Start, TimeSpan End)> Segments(TimeSpan length, IEnumerable<TimeSpan> points)
    {
        var edges = points.Where(p => p > TimeSpan.Zero && p < length).Distinct().Order().ToList();
        if (edges.Count == 0) throw new ToolException($"分割位置が動画の長さ({length:hh\\:mm\\:ss})の範囲内にありません。");
        edges.Insert(0, TimeSpan.Zero);
        edges.Add(length);
        return [.. edges.Zip(edges.Skip(1))];
    }

    /// <summary>BGRA(上から下)をNV12へ変換。720p以上はBT.709、それ未満はBT.601</summary>
    public static unsafe byte[] ToNv12(byte* bgra, int w, int h)
    {
        var dst = GC.AllocateUninitializedArray<byte>(w * h * 3 / 2);
        bool hd = h >= 720;
        int yr = hd ? 47 : 66, yg = hd ? 157 : 129, yb = hd ? 16 : 25;
        int ur = hd ? -26 : -38, ug = hd ? -86 : -74, vg = hd ? -102 : -94, vb = hd ? -10 : -18;
        nint src = (nint)bgra;
        Parallel.For(0, h / 2, pair =>
        {
            for (int row = pair * 2; row < pair * 2 + 2; row++)
            {
                byte* p = (byte*)src + (long)row * w * 4;
                int o = row * w;
                for (int x = 0; x < w; x++, p += 4)
                    dst[o + x] = (byte)(((yr * p[2] + yg * p[1] + yb * p[0] + 128) >> 8) + 16);
            }
            byte* a = (byte*)src + (long)pair * 2 * w * 4;
            byte* b = a + w * 4;
            int uv = w * h + pair * w;
            for (int x = 0; x < w; x += 2, a += 8, b += 8)
            {
                int B = (a[0] + a[4] + b[0] + b[4] + 2) >> 2;
                int G = (a[1] + a[5] + b[1] + b[5] + 2) >> 2;
                int R = (a[2] + a[6] + b[2] + b[6] + 2) >> 2;
                dst[uv + x] = (byte)(((ur * R + ug * G + 112 * B + 128) >> 8) + 128);
                dst[uv + x + 1] = (byte)(((112 * R + vg * G + vb * B + 128) >> 8) + 128);
            }
        });
        return dst;
    }
}
