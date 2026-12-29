// SPDX-License-Identifier: Apache-2.0
// 画面で選んだ内容からコマンドを作る (vtool gui)
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace VTool;

internal sealed class GuiForm : Form
{
    const string VideoFilter = "動画|*.mp4;*.mov;*.m4v;*.wmv;*.avi;*.mkv|すべてのファイル|*.*";
    static readonly string Exe = Application.ExecutablePath;

    readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    readonly List<Func<List<string>>> _builders = [];
    readonly RadioButton _powerShell = new() { Text = "PowerShell用", AutoSize = true, Checked = true };
    readonly RadioButton _ise = new() { Text = "PowerShell ISE用", AutoSize = true };
    readonly CheckBox _hidden = new() { Text = "黒い画面を隠す", AutoSize = true };
    readonly RadioButton _cmd = new() { Text = "コマンドプロンプト用", AutoSize = true };
    readonly TextBox _command = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, BackColor = SystemColors.Window };
    readonly Label _status = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    readonly Button _copy = new() { Text = "コピー", AutoSize = true }, _run = new() { Text = "実行", AutoSize = true };
    List<string>? _args;
    Process? _running;
    bool _recording;

    /// <summary>画面を開き、閉じるまで待つ</summary>
    public static void Open()
    {
        Console.CancelKeyPress += (_, e) => e.Cancel = true; // Ctrl+Cは、実行中の録画だけを止める
        var thread = new Thread(() =>
        {
            Application.EnableVisualStyles();
            using var form = new GuiForm();
            Application.Run(form);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
    }

    public GuiForm()
    {
        Text = "vtool コマンド作成";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Font;
        StartPosition = FormStartPosition.CenterScreen;

        RecordPage();
        ControlPage();
        CutPage();
        ConcatPage();
        SplitPage();
        SubsPage();
        // 余った高さを引き受ける空の行。ないと最後の行が間延びする
        foreach (TabPage page in _tabs.TabPages) ((TableLayoutPanel)page.Controls[0]).RowCount++;

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([_powerShell, _ise, _hidden, _cmd, _copy, _run]);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(8) };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, Font.Height * 5));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(_tabs, 0, 0);
        root.Controls.Add(buttons, 0, 1);
        root.Controls.Add(_command, 0, 2);
        root.Controls.Add(_status, 0, 3);
        Controls.Add(root);
        ClientSize = new Size(Font.Height * 42, Font.Height * 36);
        MinimumSize = new Size(Font.Height * 34, Font.Height * 34);

        _copy.Click += (_, _) => { Clipboard.SetText(_command.Text); Status("コピーしました。ターミナルに貼り付けて実行できます。"); };
        _run.Click += async (_, _) => await RunOrStop();
        _tabs.SelectedIndexChanged += (_, _) => UpdateCommand();
        Watch(_tabs);
        _powerShell.CheckedChanged += (_, _) => UpdateCommand();
        _ise.CheckedChanged += (_, _) => UpdateCommand();
        _hidden.CheckedChanged += (_, _) => UpdateCommand();
        UpdateCommand();
    }

    // ---- 各タブ ----

    void RecordPage()
    {
        var monitor = new RadioButton { Text = "画面全体", AutoSize = true, Checked = true };
        var active = new RadioButton { Text = "アクティブなウィンドウ", AutoSize = true };
        var select = new RadioButton { Text = "録画を始めるときにドラッグで選ぶ", AutoSize = true };
        var region = new RadioButton { Text = "座標を指定 (X,Y,幅,高さ)", AutoSize = true };
        var screens = List([.. Screen.AllScreens.Select((s, i) => $"{i + 1}: {s.Bounds.Width}x{s.Bounds.Height}{(s.Primary ? " (メイン)" : "")}")]);
        screens.SelectedIndex = Array.FindIndex(Screen.AllScreens, s => s.Primary);
        var delay = Number(3, 0, 60);
        var area = new TextBox { Text = "0,0,1280,720" };
        var pick = new Button { Text = "画面から選ぶ", AutoSize = true };
        pick.Click += async (_, _) =>
        {
            Hide();
            await Task.Delay(300); // この画面が消えるのを待つ
            try
            {
                var r = RegionPicker.Pick();
                area.Text = $"{r.X},{r.Y},{r.Width},{r.Height}";
                region.Checked = true;
            }
            catch (ToolException) { } // Escで取り消した
            Show();
            Activate();
        };
        var time = new TextBox();
        var fps = Number(30, 1, 60);
        var click = List("なし", "波紋", "色付きの円", "波紋と円");
        var color = List("標準 (左: 橙、右: 青)", "red", "orange", "yellow", "green", "blue", "purple", "pink", "white", "black");
        color.DropDownStyle = ComboBoxStyle.DropDown;
        var output = new TextBox
        {
            Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), $"vtool-{DateTime.Now:yyyyMMdd-HHmmss}.mp4"),
        };
        var yes = Overwrite();

        var p = Page("録画", () =>
        {
            Enable(monitor.Checked, screens);
            Enable(active.Checked, delay);
            Enable(region.Checked, area);
            Enable(click.SelectedIndex > 0, color);
            List<string> a = ["record", Output(output)];
            if (monitor.Checked) a.AddRange(["--monitor", $"{screens.SelectedIndex + 1}"]);
            if (active.Checked) a.AddRange(["--active", "--delay", $"{delay.Value}"]);
            if (select.Checked) a.Add("--select");
            if (region.Checked) a.AddRange(["--region", Area(area)]);
            AddTime(a, "--time", time);
            if (fps.Value != 30) a.AddRange(["--fps", $"{fps.Value}"]);
            if (click.SelectedIndex > 0)
            {
                a.AddRange(["--click", new[] { "ripple", "circle", "both" }[click.SelectedIndex - 1]]);
                if (color.Text != (string)color.Items[0])
                {
                    var name = color.Text.Trim().TrimStart('#');
                    Core.ParseColor(name);
                    a.AddRange(["--click-color", name]);
                }
            }
            if (yes.Checked) a.Add("-y");
            return a;
        });
        Row(p, "録画する範囲", monitor, screens);
        Row(p, "", active, Labeled("待ち時間 (秒)", delay));
        Row(p, "", select);
        Row(p, "", region, pick);
        Row(p, "", area);
        Row(p, "録画時間", time, Hint("例 0:30。空欄なら止めるまで"));
        Row(p, "1秒のコマ数", fps);
        Row(p, "クリックの表示", click);
        Row(p, "クリックの色", color, Hint("FF0000 の形も可"));
        Row(p, "保存先", output, Browse(output, save: true));
        Row(p, "", yes);
    }

    void ControlPage()
    {
        var pause = new RadioButton { Text = "一時停止", AutoSize = true, Checked = true };
        var resume = new RadioButton { Text = "再開", AutoSize = true };
        var stop = new RadioButton { Text = "停止して保存", AutoSize = true };
        var p = Page("録画中の操作", () => [pause.Checked ? "pause" : resume.Checked ? "resume" : "stop"]);
        Row(p, "録画中の動画を", pause);
        Row(p, "", resume);
        Row(p, "", stop);
        Row(p, "", Hint("録画とは別のターミナルで実行します"));
    }

    void CutPage()
    {
        TextBox input = new(), output = new(), start = new(), end = new(), area = new();
        var yes = Overwrite();
        var p = Page("切り出し", () =>
        {
            List<string> a = ["cut", Input(input, "動画"), Output(output)];
            AddTime(a, "--start", start);
            AddTime(a, "--end", end);
            if (area.Text.Trim() != "") a.AddRange(["--region", Area(area)]);
            if (yes.Checked) a.Add("-y");
            return a;
        });
        Row(p, "動画", input, Browse(input, suggest: output, suffix: "-cut"));
        Row(p, "開始", start, Hint("例 0:10。空欄なら最初から"));
        Row(p, "終了", end, Hint("例 0:45。空欄なら最後まで"));
        Row(p, "映像の範囲", area, Hint("X,Y,幅,高さ。空欄なら全体"));
        Row(p, "保存先", output, Browse(output, save: true));
        Row(p, "", yes);
    }

    void ConcatPage()
    {
        var files = new ListBox { Height = Font.Height * 8, HorizontalScrollbar = true, IntegralHeight = false };
        var output = new TextBox();
        var yes = Overwrite();
        var p = Page("結合", () =>
        {
            if (files.Items.Count < 2) throw new ToolException("動画を2つ以上追加してください。");
            List<string> a = ["concat", .. files.Items.Cast<string>(), "-o", Output(output)];
            if (yes.Checked) a.Add("-y");
            return a;
        });
        Button Action(string text, Action act)
        {
            var b = new Button { Text = text, AutoSize = true };
            b.Click += (_, _) => { act(); UpdateCommand(); };
            return b;
        }
        void Move(int by)
        {
            int i = files.SelectedIndex, to = i + by;
            if (i < 0 || to < 0 || to >= files.Items.Count) return;
            var item = files.Items[i];
            files.Items.RemoveAt(i);
            files.Items.Insert(to, item);
            files.SelectedIndex = to;
        }
        var side = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown };
        side.Controls.AddRange([
            Action("追加...", () =>
            {
                using var d = new OpenFileDialog { Filter = VideoFilter, Multiselect = true };
                if (d.ShowDialog(this) != DialogResult.OK) return;
                files.Items.AddRange(d.FileNames);
                if (output.Text == "") output.Text = Suggest(d.FileNames[0], "-joined");
            }),
            Action("上へ", () => Move(-1)),
            Action("下へ", () => Move(1)),
            Action("外す", () => { if (files.SelectedIndex >= 0) files.Items.RemoveAt(files.SelectedIndex); }),
        ]);
        Row(p, "動画 (上から順)", files, side);
        Row(p, "保存先", output, Browse(output, save: true));
        Row(p, "", yes);
    }

    void SplitPage()
    {
        TextBox input = new(), at = new() { Text = "1:00,2:30" }, every = new() { Text = "5:00" }, folder = new();
        var byPoint = new RadioButton { Text = "位置を指定 (カンマ区切り)", AutoSize = true, Checked = true };
        var byLength = new RadioButton { Text = "一定の長さごと", AutoSize = true };
        var yes = Overwrite();
        var browse = new Button { Text = "参照...", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog();
            if (d.ShowDialog(this) == DialogResult.OK) folder.Text = d.SelectedPath;
        };
        var p = Page("分割", () =>
        {
            Enable(byPoint.Checked, at);
            Enable(byLength.Checked, every);
            List<string> a = ["split", Input(input, "動画")];
            if (byPoint.Checked)
            {
                var points = at.Text.Split(',').Select(s => s.Trim()).ToList();
                points.ForEach(s => Core.ParseTime(s));
                a.AddRange(["--at", string.Join(",", points)]);
            }
            else
            {
                if (Core.ParseTime(every.Text.Trim()) <= TimeSpan.Zero) throw new ToolException("分割する長さは0より大きくしてください。");
                a.AddRange(["--every", every.Text.Trim()]);
            }
            // 末尾の \ は、直後の引用符を打ち消してしまうので外す
            var dir = folder.Text.Trim();
            if (dir.Length > 3) dir = dir.TrimEnd('\\');
            if (dir != "") a.AddRange(["--outdir", dir]);
            if (yes.Checked) a.Add("-y");
            return a;
        });
        Row(p, "動画", input, Browse(input));
        Row(p, "分け方", byPoint);
        Row(p, "", at, Hint("例 1:00,2:30"));
        Row(p, "", byLength);
        Row(p, "", every, Hint("例 5:00"));
        Row(p, "保存先フォルダ", folder, browse);
        Row(p, "", yes);
    }

    void SubsPage()
    {
        TextBox input = new(), srt = new(), output = new();
        var font = new ComboBox { Text = "Yu Gothic UI" };
        font.Items.AddRange([.. FontFamily.Families.Select(f => (object)f.Name)]);
        var size = Number(5, 1, 20);
        var yes = Overwrite();
        var p = Page("字幕", () =>
        {
            List<string> a = ["subs", Input(input, "動画"), Input(srt, "字幕ファイル"), Output(output)];
            if (font.Text.Trim() is not ("" or "Yu Gothic UI")) a.AddRange(["--font", font.Text.Trim()]);
            if (size.Value != 5) a.AddRange(["--size", $"{size.Value}"]);
            if (yes.Checked) a.Add("-y");
            return a;
        });
        Row(p, "動画", input, Browse(input, suggest: output, suffix: "-subs"));
        Row(p, "字幕 (SRT)", srt, Browse(srt, filter: "字幕|*.srt|すべてのファイル|*.*"));
        Row(p, "フォント", font);
        Row(p, "文字の大きさ", size, Hint("動画の高さに対する%"));
        Row(p, "保存先", output, Browse(output, save: true));
        Row(p, "", yes);
    }

    // ---- コマンドの表示と実行 ----

    void UpdateCommand()
    {
        try
        {
            _args = _builders[Math.Max(0, _tabs.SelectedIndex)](); // 表示前は -1
            // 録画中の操作は何も表示せずすぐ終わるので、ISEの中でもそのまま実行できる
            bool window = _ise.Checked && _args[0] is not ("pause" or "resume" or "stop");
            Enable(window, _hidden);
            bool hidden = window && _hidden.Checked;
            _command.Text = window ? CommandLine.ForIse(Exe, _args, hidden)
                : _cmd.Checked ? CommandLine.ForCmd(Exe, _args)
                : CommandLine.ForPowerShell(Exe, _args);
            if (_running == null) Status(!hidden ? "" : _args[0] == "record"
                ? "失敗しても表示されません。録画は「録画中の操作」の停止コマンドで止めます。"
                : "失敗しても表示されません。保存先のファイルで確認してください。");
        }
        catch (ToolException e)
        {
            _args = null;
            _command.Text = "";
            if (_running == null) Status(e.Message, error: true);
        }
        _copy.Enabled = _args != null;
        _run.Text = _recording ? "録画を停止" : "実行";
        _run.Enabled = _running == null ? _args != null : _recording;
    }

    async Task RunOrStop()
    {
        if (_running != null)
        {
            _run.Enabled = false;
            Status("停止しています...");
            try { await Task.Run(RecordControl.StopAsync); }
            catch (ToolException e) { Status(e.Message, error: true); }
            return;
        }
        if (_args is not { } args) return;
        _recording = args[0] == "record";
        try
        {
            _running = Process.Start(new ProcessStartInfo(Exe, string.Join(" ", args.Select(CommandLine.Double))) { UseShellExecute = false });
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            _recording = false;
            Status(e.Message, error: true);
            return;
        }
        UpdateCommand();
        Status(_recording ? "録画中です。この画面の「録画を停止」か、vtool stop で止められます。" : "実行中です...");
        if (_recording) WindowState = FormWindowState.Minimized; // この画面が録画に映らないようにする
        var process = _running!;
        await Task.Run(process.WaitForExit);
        int code = process.ExitCode;
        process.Dispose();
        (_running, _recording) = (null, false);
        if (IsDisposed) return;
        WindowState = FormWindowState.Normal;
        UpdateCommand();
        if (code == 0) Status("完了しました。");
        else Status("失敗しました。理由はターミナルに表示されています。", error: true);
    }

    void Status(string text, bool error = false)
    {
        _status.Text = text;
        _status.ForeColor = error ? Color.Firebrick : SystemColors.ControlText;
    }

    // ---- 入力の確認 ----

    static string Input(TextBox t, string what)
    {
        var path = t.Text.Trim().Trim('"');
        if (path == "") throw new ToolException($"{what}を選んでください。");
        return File.Exists(path) ? path : throw new ToolException($"ファイルがありません: {path}");
    }

    static string Output(TextBox t)
    {
        var path = t.Text.Trim().Trim('"');
        if (path == "") throw new ToolException("保存先を指定してください。");
        return path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? path : throw new ToolException("保存先は .mp4 にしてください。");
    }

    static string Area(TextBox t)
    {
        var r = VTool.Region.Parse(t.Text.Replace(" ", ""));
        if (r.Width < 64 || r.Height < 64) throw new ToolException("範囲は64x64以上にしてください。");
        return $"{r.X},{r.Y},{r.Width},{r.Height}";
    }

    static void AddTime(List<string> a, string option, TextBox t)
    {
        var s = t.Text.Trim();
        if (s == "") return;
        Core.ParseTime(s);
        a.AddRange([option, s]);
    }

    // ---- 部品 ----

    TableLayoutPanel Page(string title, Func<List<string>> build)
    {
        var p = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoScroll = true, Padding = new Padding(6) };
        p.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        p.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        p.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var page = new TabPage(title) { UseVisualStyleBackColor = true };
        page.Controls.Add(p);
        _tabs.TabPages.Add(page);
        _builders.Add(build);
        return p;
    }

    static void Row(TableLayoutPanel p, string label, Control main, Control? extra = null)
    {
        int row = p.RowCount++;
        p.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        p.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
        main.Anchor = main is NumericUpDown ? AnchorStyles.Left : AnchorStyles.Left | AnchorStyles.Right;
        p.Controls.Add(main, 1, row);
        if (extra == null) return;
        extra.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        p.Controls.Add(extra, 2, row);
    }

    static ComboBox List(params string[] items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        c.Items.AddRange(items);
        c.SelectedIndex = 0;
        return c;
    }

    static NumericUpDown Number(int value, int min, int max) => new() { Minimum = min, Maximum = max, Value = value, AutoSize = true };
    static CheckBox Overwrite() => new() { Text = "同じ名前のファイルがあれば上書きする", AutoSize = true };
    static Label Hint(string text) => new() { Text = text, AutoSize = true, ForeColor = SystemColors.GrayText };
    static void Enable(bool on, Control c) { if (c.Enabled != on) c.Enabled = on; }

    static FlowLayoutPanel Labeled(string text, Control c)
    {
        var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        f.Controls.Add(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left });
        f.Controls.Add(c);
        return f;
    }

    static string Suggest(string input, string suffix) =>
        Path.Combine(Path.GetDirectoryName(input)!, Path.GetFileNameWithoutExtension(input) + suffix + ".mp4");

    Button Browse(TextBox target, bool save = false, string filter = VideoFilter, TextBox? suggest = null, string suffix = "")
    {
        var b = new Button { Text = "参照...", AutoSize = true };
        b.Click += (_, _) =>
        {
            // 上書きの確認は -y の役目なので、ここでは聞かない
            using FileDialog d = save ? new SaveFileDialog { Filter = "MP4|*.mp4", DefaultExt = "mp4", OverwritePrompt = false } : new OpenFileDialog { Filter = filter };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            target.Text = d.FileName;
            if (suggest is { Text: "" }) suggest.Text = Suggest(d.FileName, suffix);
        };
        return b;
    }

    /// <summary>どこかが変わるたびにコマンドを作り直す</summary>
    void Watch(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            switch (c)
            {
                case TextBox or ComboBox: c.TextChanged += (_, _) => UpdateCommand(); break;
                case NumericUpDown n: n.ValueChanged += (_, _) => UpdateCommand(); break;
                case RadioButton r: r.CheckedChanged += (_, _) => UpdateCommand(); break;
                case CheckBox k: k.CheckedChanged += (_, _) => UpdateCommand(); break;
            }
            if (c is not (NumericUpDown or ComboBox)) Watch(c);
        }
    }
}
