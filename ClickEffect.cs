// SPDX-License-Identifier: Apache-2.0
// 録画に、マウスのクリックを示す波紋と色付きの円を描く
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace VTool;

internal sealed class ClickEffect
{
    const double RippleSeconds = 0.5, FadeSeconds = 0.2;

    sealed class Button(int key, Color color)
    {
        public readonly int Key = key;
        public readonly Color Color = color;
        public bool Down;
        public Point At;
        public double LastDown = double.NegativeInfinity;
    }
    readonly record struct Ripple(Point At, double Start, Color Color);

    readonly bool _ripple, _circle;
    readonly Button[] _buttons;
    readonly List<Ripple> _ripples = [];
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly float _scale = GetDpiForSystem() / 96f;
    double _previous = double.NegativeInfinity;

    ClickEffect(bool ripple, bool circle, Color left, Color right)
    {
        (_ripple, _circle) = (ripple, circle);
        // GetAsyncKeyStateは物理的なボタンを返すので、左右を入れ替える設定なら逆にする
        bool swapped = GetSystemMetrics(23) != 0;
        _buttons = [new Button(swapped ? 2 : 1, left), new Button(swapped ? 1 : 2, right)];
    }

    /// <param name="kind">ripple / circle / both。nullなら何も描かない</param>
    public static ClickEffect? Create(string? kind, string? color)
    {
        if (kind == null)
            return color == null ? null : throw new ToolException("--click-color は --click と一緒に指定してください。");
        if (kind is not ("ripple" or "circle" or "both"))
            throw new ToolException("--click は ripple / circle / both のどれかを指定してください。");
        Color left = Color.FromArgb(255, 140, 0), right = Color.FromArgb(30, 144, 255);
        if (color != null)
        {
            var (r, g, b) = Core.ParseColor(color);
            left = right = Color.FromArgb(r, g, b);
        }
        return new ClickEffect(kind != "circle", kind != "ripple", left, right);
    }

    /// <summary>1コマごとに呼ぶ。originは録画範囲の左上</summary>
    public void Draw(nint dc, Point origin)
    {
        double now = _clock.Elapsed.TotalSeconds;
        bool continuous = now - _previous < 0.5; // 一時停止していた間のクリックは描かない
        _previous = now;
        GetCursorPos(out var cursor);
        foreach (var b in _buttons)
        {
            int state = GetAsyncKeyState(b.Key);
            bool down = (state & 0x8000) != 0;
            bool clicked = (state & 1) != 0 && continuous; // コマの間に押して離した場合も拾う
            if ((down || clicked) && !b.Down) _ripples.Add(new Ripple(cursor, now, b.Color));
            if (down || clicked) (b.At, b.LastDown) = (cursor, now);
            b.Down = down;
        }
        _ripples.RemoveAll(r => now - r.Start >= RippleSeconds);

        bool circles = _circle && _buttons.Any(b => now - b.LastDown < FadeSeconds);
        if (!circles && !(_ripple && _ripples.Count > 0)) return;

        using var g = Graphics.FromHdc(dc);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (circles)
            foreach (var b in _buttons)
            {
                double left = 1 - (now - b.LastDown) / FadeSeconds;
                if (left <= 0) continue;
                using var brush = new SolidBrush(Color.FromArgb((int)(130 * left), b.Color));
                g.FillEllipse(brush, Around(b.At, origin, 22 * _scale));
            }
        if (_ripple)
            foreach (var r in _ripples)
            {
                double t = (now - r.Start) / RippleSeconds;
                using var pen = new Pen(Color.FromArgb((int)(230 * (1 - t)), r.Color), 4 * _scale);
                g.DrawEllipse(pen, Around(r.At, origin, (float)(10 + 35 * t) * _scale));
            }
    }

    static RectangleF Around(Point p, Point origin, float radius) =>
        new(p.X - origin.X - radius, p.Y - origin.Y - radius, radius * 2, radius * 2);

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] static extern uint GetDpiForSystem();
}
