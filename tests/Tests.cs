// SPDX-License-Identifier: Apache-2.0
// Core.cs と Args.cs の単体テスト。外部パッケージは使わない。失敗があれば終了コード1
using System.Text;
using VTool;

int passed = 0, failed = 0;
Console.OutputEncoding = Encoding.UTF8;
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

void Test(string name, Action body)
{
    try { body(); passed++; Console.WriteLine($"OK   {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL {name}: {e.GetType().Name}: {e.Message}"); }
}
static void Eq<T>(T expected, T actual, string what = "")
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what} 期待={expected} 実際={actual}");
}
static void Throws(Action body, string what = "")
{
    try { body(); }
    catch (ToolException) { return; }
    throw new Exception($"{what} ToolExceptionが発生しない");
}
static TimeSpan Sec(double s) => TimeSpan.FromSeconds(s);

Test("時刻: 正しい形式", () =>
{
    foreach (var (text, seconds) in new[] { ("0", 0), ("90", 90), ("1:30", 90), ("0:01:30.5", 90.5), ("1:00:00", 3600), ("0:10", 10) })
        Eq(Sec(seconds), Core.ParseTime(text), text);
});
Test("時刻: 不正な形式", () =>
{
    foreach (var s in new[] { "", "abc", "-1", "1:", ":30", "1:2:3:4", "1.", "1,5", " 1" }) Throws(() => Core.ParseTime(s), $"'{s}'");
});

Test("範囲: 正しい形式", () =>
{
    Eq(new Region(100, 200, 1280, 720), Region.Parse("100,200,1280,720"));
    Eq(new Region(-1920, -5, 640, 480), Region.Parse("-1920,-5,640,480"), "負の座標");
});
Test("範囲: 奇数の幅と高さは偶数に切り捨て", () => Eq(new Region(1, 3, 100, 200), Region.Parse("1,3,101,201")));
Test("範囲: 不正な形式", () =>
{
    foreach (var s in new[] { "", "1,2,3", "1,2,3,4,5", "1,2,-3,4", "a,b,c,d", "1, 2,3,4", "1.5,2,3,4" }) Throws(() => Region.Parse(s), $"'{s}'");
});

Test("色: 名前と16進数", () =>
{
    Eq(((byte)255, (byte)0, (byte)0), Core.ParseColor("Red"));
    Eq(((byte)0x12, (byte)0xAB, (byte)0xEF), Core.ParseColor("12abEF"));
    Eq(((byte)0x12, (byte)0xAB, (byte)0xEF), Core.ParseColor("#12ABEF"));
    foreach (var s in new[] { "", "nocolor", "FFF", "GG0000", "FF00000" }) Throws(() => Core.ParseColor(s), $"'{s}'");
});

const string Japanese = "日本語の字幕 カタカナ 髙﨑①";
Test("文字コード: UTF-8 / BOM付き / UTF-16LE / Shift_JIS", () =>
{
    Eq(Japanese, Core.Decode(Encoding.UTF8.GetBytes(Japanese)), "UTF-8");
    Eq(Japanese, Core.Decode([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Japanese)]), "BOM付き");
    Eq(Japanese, Core.Decode([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Japanese)]), "UTF-16LE");
    Eq(Japanese, Core.Decode(Encoding.GetEncoding(932).GetBytes(Japanese)), "Shift_JIS");
});

Test("SRT: 2行の字幕、タグの除去、時刻順", () =>
{
    var cues = Core.ParseSrt("2\n00:00:04,000 --> 00:00:05,500\n<i>後</i>の字幕\n2行目\n\n1\n00:00:01,000 --> 00:00:02.5\n{\\an8}先\n");
    Eq(2, cues.Count, "件数");
    Eq(new Cue(Sec(1), Sec(2.5), "先"), cues[0]);
    Eq(new Cue(Sec(4), Sec(5.5), "後の字幕\n2行目"), cues[1]);
});
Test("SRT: 改行コードがCRLFとCR", () =>
{
    const string srt = "1\n00:00:01,000 --> 00:00:02,000\nA\nB\n\n2\n01:00:03,000 --> 01:00:04,000\nC\n";
    foreach (var newline in new[] { "\r\n", "\r" })
    {
        var cues = Core.ParseSrt(srt.Replace("\n", newline));
        Eq(2, cues.Count, "件数");
        Eq("A\nB", cues[0].Text);
        Eq(Sec(3603), cues[1].Start);
    }
});
Test("SRT: 空の字幕と、終了が開始以前の字幕は無視", () =>
{
    var cues = Core.ParseSrt("1\n00:00:01,000 --> 00:00:02,000\n\n2\n00:00:05,000 --> 00:00:05,000\n長さ0\n\n3\n00:00:06,000 --> 00:00:07,000\n有効");
    Eq(1, cues.Count, "件数");
    Eq("有効", cues[0].Text);
});
Test("SRT: 不正な内容", () =>
{
    Throws(() => Core.ParseSrt(""), "空");
    Throws(() => Core.ParseSrt("ただの文章"), "SRTではない");
    Throws(() => Core.ParseSrt("1\n0:0 --> 0:1\nA"), "時刻が不正");
});

Test("分割: 並べ替え、重複と範囲外の除去", () =>
{
    var s = Core.Segments(Sec(10), [Sec(7), Sec(3), Sec(3), Sec(0), Sec(10), Sec(99)]);
    Eq("0-3 3-7 7-10", string.Join(' ', s.Select(x => $"{x.Start.TotalSeconds}-{x.End.TotalSeconds}")));
});
Test("分割: 有効な位置がない", () =>
{
    Throws(() => Core.Segments(Sec(10), []));
    Throws(() => Core.Segments(Sec(10), [Sec(0), Sec(10), Sec(11)]));
});

// 規格の係数から計算した値と比べる。整数演算の丸めがあるので±2まで許す
static void CheckColor(int height, double kr, double kb)
{
    const int w = 4;
    foreach (var (r, g, b) in new[] { (0, 0, 0), (255, 255, 255), (255, 0, 0), (0, 255, 0), (0, 0, 255), (128, 128, 128), (200, 100, 50) })
    {
        var nv12 = Convert(w, height, (_, _) => (r, g, b));
        double y = kr * r + (1 - kr - kb) * g + kb * b;
        var expected = new[] { 16 + y * 219 / 255, 128 + (b - y) / (2 * (1 - kb)) * 224 / 255, 128 + (r - y) / (2 * (1 - kr)) * 224 / 255 };
        Eq(w * height * 3 / 2, nv12.Length, "長さ");
        for (int i = 0; i < nv12.Length; i++)
        {
            int plane = i < w * height ? 0 : 1 + i % 2;
            if (Math.Abs(nv12[i] - expected[plane]) > 2)
                throw new Exception($"RGB({r},{g},{b}) {"YUV"[plane]}[{i}] 期待={expected[plane]:F1} 実際={nv12[i]}");
        }
    }
}
static unsafe byte[] Convert(int w, int h, Func<int, int, (int R, int G, int B)> color)
{
    var bgra = new byte[w * h * 4];
    for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            var (r, g, b) = color(x, y);
            int i = (y * w + x) * 4;
            (bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3]) = ((byte)b, (byte)g, (byte)r, 255);
        }
    fixed (byte* p = bgra) return Core.ToNv12(p, w, h);
}
Test("NV12: 720p未満はBT.601", () => CheckColor(718, 0.299, 0.114));
Test("NV12: 720p以上はBT.709", () => CheckColor(720, 0.2126, 0.0722));
Test("NV12: 画素の位置と上下左右の向き", () =>
{
    // 左上だけ白、左下の2x2だけ赤、残りは黒
    var n = Convert(4, 4, (x, y) => (x, y) == (0, 0) ? (255, 255, 255) : x < 2 && y >= 2 ? (255, 0, 0) : (0, 0, 0));
    Eq(true, n[0] > 230, "左上の明るさ");
    Eq((byte)16, n[1], "左上の右隣");
    Eq((byte)16, n[4], "左上の下");
    Eq((byte)128, n[17], "上段のV");
    Eq(true, n[21] > 230, "左下のV");
    Eq((byte)128, n[23], "右下のV");
});

Test("引数: ファイル、値つきオプション、フラグ", () =>
{
    var a = new Args(["record", "out.mp4", "--select", "--time", "0:10", "-y", "b.mp4"]);
    Eq("out.mp4|b.mp4", string.Join('|', a.Files));
    Eq("0:10", a.Get("--time"));
    Eq(true, a.Has("--select") && a.Has("-y"));
    Eq(false, a.Has("--region"));
    Eq(null, a.Get("--region"));
});
Test("引数: --active は値を取らない", () =>
{
    var a = new Args(["record", "--active", "out.mp4", "--delay", "5"]);
    Eq("out.mp4", string.Join('|', a.Files));
    Eq(true, a.Has("--active"));
    Eq(5, a.Int("--delay", 3, 0, 60));
});
Test("引数: 負の座標を値として受け取る", () => Eq("-1920,0,640,480", new Args(["record", "--region", "-1920,0,640,480"]).Get("--region")));
Test("引数: 値がない", () => Throws(() => new Args(["record", "a.mp4", "--time"])));
Test("引数: 整数の範囲", () =>
{
    Eq(30, new Args(["record"]).Int("--fps", 30, 1, 60), "省略時");
    foreach (var s in new[] { "1", "60" }) Eq(int.Parse(s), new Args(["record", "--fps", s]).Int("--fps", 30, 1, 60));
    foreach (var s in new[] { "0", "61", "abc", "1.5" }) Throws(() => new Args(["record", "--fps", s]).Int("--fps", 30, 1, 60), s);
});
Test("引数: 使えないオプションとファイル数", () =>
{
    new Args(["cut", "a", "b", "-y", "--start", "1"]).Allow(2, 2, "--start");
    Throws(() => new Args(["cut", "a", "b", "--fps", "1"]).Allow(2, 2, "--start"), "オプション");
    Throws(() => new Args(["cut", "a"]).Allow(2, 2), "不足");
    Throws(() => new Args(["cut", "a", "b", "c"]).Allow(2, 2), "過剰");
});

Test("コマンド: PowerShellとコマンドプロンプトの引用符", () =>
{
    string[] a = ["cut", @"C:\My Videos\a.mp4", "--region", "0,0,640,360", "日本語.mp4", "it's $5.mp4", "-y"];
    Eq(@"& 'C:\My App\vtool.exe' cut 'C:\My Videos\a.mp4' --region '0,0,640,360' 日本語.mp4 'it''s $5.mp4' -y", CommandLine.ForPowerShell(@"C:\My App\vtool.exe", a));
    Eq(@"C:\vtool.exe cut ""C:\My Videos\a.mp4"" --region ""0,0,640,360"" 日本語.mp4 ""it's $5.mp4"" -y", CommandLine.ForCmd(@"C:\vtool.exe", a));
});

Test("コマンド: PowerShell ISEの引用符", () =>
{
    string[] a = ["cut", @"C:\My Videos\a.mp4", "--region", "0,0,640,360", "日本語.mp4", "it's $5.mp4", "-y"];
    Eq(@"Start-Process 'C:\It''s App\vtool.exe' -ArgumentList 'cut ""C:\My Videos\a.mp4"" --region ""0,0,640,360"" 日本語.mp4 ""it''s $5.mp4"" -y'", CommandLine.ForIse(@"C:\It's App\vtool.exe", a));
    Eq(@"Start-Process 'C:\vtool.exe' -ArgumentList 'record a.mp4' -WindowStyle Hidden", CommandLine.ForIse(@"C:\vtool.exe", ["record", "a.mp4"], hidden: true));
});

Console.WriteLine($"\n成功 {passed} / 失敗 {failed}");
return failed == 0 ? 0 : 1;
