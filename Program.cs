// SPDX-License-Identifier: Apache-2.0
using System.Text;
using System.Windows.Forms;
using Windows.Storage;

namespace VTool;

internal static class Program
{
    const string Help = """
        vtool - 画面録画・結合・分割・字幕 (Windows標準機能のみ使用)

          vtool record 出力.mp4 [--select | --region X,Y,幅,高さ | --monitor 番号 | --active [--delay 3]]
                      [--time 時間] [--fps 30] [--click ripple|circle|both] [--click-color 色]
          vtool gui                        画面で選んでコマンドを作る
          vtool pause | resume | stop      録画中のvtoolを別のターミナルから操作
          vtool concat 入力1 入力2 ... -o 出力.mp4
          vtool split  入力 (--at 1:00,2:30 | --every 5:00) [--outdir フォルダ]
          vtool cut    入力 出力.mp4 [--start 0:10] [--end 0:45] [--region X,Y,幅,高さ]
          vtool subs   入力 字幕.srt 出力.mp4 [--font "Yu Gothic UI"] [--size 5]

          -y  既存のファイルを上書き      録画中のキー: p 一時停止/再開、q または Ctrl+C 停止
        """;

    static async Task<int> Main(string[] argv)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); // 拡大表示でも実ピクセルで扱う
        if (argv.Length == 0 || argv[0] is "-h" or "--help" or "help")
        {
            Console.WriteLine(Help);
            return 0;
        }
        try
        {
            var a = new Args(argv);
            switch (argv[0])
            {
                case "record": await Record(a); break;
                case "gui": a.Allow(0, 0); GuiForm.Open(); break;
                case "pause": a.Allow(0, 0); RecordControl.SetPaused(true); break;
                case "resume": a.Allow(0, 0); RecordControl.SetPaused(false); break;
                case "stop": a.Allow(0, 0); await RecordControl.StopAsync(); break;
                case "concat": await Concat(a); break;
                case "split": await Split(a); break;
                case "cut": await Cut(a); break;
                case "subs": await Subs(a); break;
                default: throw new ToolException($"不明なコマンドです: {argv[0]} (使い方: vtool --help)");
            }
            return 0;
        }
        catch (ToolException e)
        {
            Console.Error.WriteLine($"エラー: {e.Message}");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"予期しないエラー (0x{e.HResult:X8}): {e}");
        }
        return 1;
    }

    static async Task Record(Args a)
    {
        a.Allow(1, 1, "--region", "--select", "--monitor", "--active", "--delay", "--click", "--click-color", "--time", "--fps");
        if (new[] { "--region", "--select", "--monitor", "--active" }.Count(a.Has) > 1)
            throw new ToolException("--region / --select / --monitor / --active はどれか1つだけ指定してください。");
        if (a.Has("--delay") && !a.Has("--active")) throw new ToolException("--delay は --active と一緒に指定してください。");
        int fps = a.Int("--fps", 30, 1, 60);
        var click = ClickEffect.Create(a.Get("--click"), a.Get("--click-color"));
        TimeSpan? limit = a.Get("--time") is { } t ? Core.ParseTime(t) : null;

        Region region;
        ActiveWindow? window = null;
        if (a.Has("--select")) region = RegionPicker.Pick();
        else if (a.Has("--active"))
        {
            int delay = a.Int("--delay", 3, 0, 60);
            if (delay > 0) Console.Error.WriteLine($"{delay}秒後にアクティブなウィンドウを録画します。録画したいウィンドウをクリックしてください。");
            await Task.Delay(TimeSpan.FromSeconds(delay));
            window = ActiveWindow.Find();
            region = window.Region;
        }
        else if (a.Get("--region") is { } text) region = Region.Parse(text);
        else
        {
            var screens = Screen.AllScreens;
            var screen = a.Has("--monitor")
                ? screens[a.Int("--monitor", 1, 1, screens.Length) - 1]
                : Screen.PrimaryScreen ?? screens[0];
            region = new Region(screen.Bounds.X, screen.Bounds.Y, screen.Bounds.Width, screen.Bounds.Height).Even();
        }
        var v = SystemInformation.VirtualScreen;
        if (region.Width < 64 || region.Height < 64) throw new ToolException("範囲は64x64以上にしてください。");
        // ウィンドウは画面から少しはみ出していることがあり、録画中にも動くので調べない
        if (window == null && (region.X < v.Left || region.Y < v.Top || region.X + region.Width > v.Right || region.Y + region.Height > v.Bottom))
            throw new ToolException($"範囲が画面の外に出ています。画面全体: {v.X},{v.Y},{v.Width},{v.Height}");

        using var control = new RecordControl();
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        await Save(a.Files[0], a.Has("-y"), async file =>
        {
            Console.Error.WriteLine($"録画中 {region.X},{region.Y},{region.Width},{region.Height} {fps}fps  一時停止/再開: p  停止: q または Ctrl+C");
            var job = Recorder.RecordAsync(region, window != null ? window.Position : () => (region.X, region.Y), fps, limit, file, click, () => control.Paused, stop.Token);
            bool wasPaused = false;
            while (!job.IsCompleted)
            {
                if (!Console.IsInputRedirected && Console.KeyAvailable)
                {
                    var key = Console.ReadKey(true).Key;
                    if (key == ConsoleKey.Q) stop.Cancel();
                    else if (key == ConsoleKey.P) control.TogglePause();
                }
                if (control.StopRequested) stop.Cancel();
                if (control.Paused != wasPaused)
                {
                    wasPaused = !wasPaused;
                    Console.Error.WriteLine(wasPaused ? "一時停止中" : "録画を再開しました");
                }
                await Task.WhenAny(job, Task.Delay(100));
            }
            await job;
        });
    }

    static async Task Concat(Args a)
    {
        a.Allow(2, int.MaxValue, "-o");
        var output = a.Get("-o") ?? throw new ToolException("-o で出力ファイルを指定してください。");
        var inputs = a.Files.Select(Input).ToList();
        await Save(output, a.Has("-y"), f => Editor.ConcatAsync(inputs, f));
    }

    static async Task Split(Args a)
    {
        a.Allow(1, 1, "--at", "--every", "--outdir");
        if (a.Has("--at") == a.Has("--every")) throw new ToolException("--at か --every のどちらかを指定してください。");
        var input = Input(a.Files[0]);
        var length = (await Editor.OpenAsync(input)).OriginalDuration;
        var points = new List<TimeSpan>();
        if (a.Get("--at") is { } at) points.AddRange(at.Split(',').Select(s => Core.ParseTime(s.Trim())));
        else
        {
            var step = Core.ParseTime(a.Get("--every")!);
            if (step < TimeSpan.FromSeconds(1)) throw new ToolException("--every は1秒以上にしてください。");
            for (var t = step; t < length; t += step) points.Add(t);
        }
        var dir = Path.GetFullPath(a.Get("--outdir") ?? Path.GetDirectoryName(input)!);
        Directory.CreateDirectory(dir);
        var parts = Core.Segments(length, points)
            .Select((s, i) => (s.Start, s.End, Path: Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(input)}_{i + 1:000}.mp4"))).ToList();
        if (!a.Has("-y") && parts.FirstOrDefault(p => File.Exists(p.Path)).Path is { } exists)
            throw new ToolException($"出力ファイルが既にあります: {exists} (上書きするには -y)");
        foreach (var p in parts)
            await Save(p.Path, a.Has("-y"), f => Editor.CutAsync(input, p.Start, p.End, null, f));
    }

    static async Task Cut(Args a)
    {
        a.Allow(2, 2, "--start", "--end", "--region");
        var input = Input(a.Files[0]);
        var start = Core.ParseTime(a.Get("--start") ?? "0");
        TimeSpan? end = a.Get("--end") is { } e ? Core.ParseTime(e) : null;
        Region? region = a.Get("--region") is { } r ? Region.Parse(r) : null;
        await Save(a.Files[1], a.Has("-y"), f => Editor.CutAsync(input, start, end, region, f));
    }

    static async Task Subs(Args a)
    {
        a.Allow(3, 3, "--font", "--size");
        var input = Input(a.Files[0]);
        var cues = Core.ParseSrt(Core.Decode(File.ReadAllBytes(Input(a.Files[1]))));
        int size = a.Int("--size", 5, 1, 20); // 動画の高さに対する%
        await Save(a.Files[2], a.Has("-y"), f => Editor.SubtitleAsync(input, cues, a.Get("--font") ?? "Yu Gothic UI", size, f));
    }

    static string Input(string path)
    {
        var full = Path.GetFullPath(path);
        return File.Exists(full) ? full : throw new ToolException($"ファイルがありません: {path}");
    }

    /// <summary>一時ファイルに書き、成功したときだけ本来の名前にする</summary>
    static async Task Save(string path, bool overwrite, Func<StorageFile, Task> write)
    {
        var full = Path.GetFullPath(path);
        if (!full.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) throw new ToolException("出力は .mp4 にしてください。");
        if (File.Exists(full) && !overwrite) throw new ToolException($"出力ファイルが既にあります: {full} (上書きするには -y)");
        var dir = Path.GetDirectoryName(full)!;
        if (!Directory.Exists(dir)) throw new ToolException($"出力先フォルダがありません: {dir}");
        var temp = Path.Combine(dir, $"vtool-{Guid.NewGuid():N}.mp4");
        try
        {
            File.Create(temp).Dispose();
            await write(await StorageFile.GetFileFromPathAsync(temp));
            File.Move(temp, full, overwrite);
            Console.WriteLine($"保存しました: {full}");
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { }
        }
    }
}
