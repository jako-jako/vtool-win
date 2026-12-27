// SPDX-License-Identifier: Apache-2.0
// マウスのドラッグで録画範囲を選ぶ
using System.Drawing;
using System.Windows.Forms;

namespace VTool;

internal sealed class RegionPicker : Form
{
    Point _start, _end;
    bool _dragging;

    Rectangle Selection => Rectangle.FromLTRB(Math.Min(_start.X, _end.X), Math.Min(_start.Y, _end.Y),
        Math.Max(_start.X, _end.X), Math.Max(_start.Y, _end.Y));

    RegionPicker()
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = SystemInformation.VirtualScreen;
        BackColor = Color.Black;
        Opacity = 0.4;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
    }

    public static Region Pick()
    {
        Region? result = null;
        var thread = new Thread(() =>
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            using var form = new RegionPicker();
            if (form.ShowDialog() != DialogResult.OK) return;
            var s = form.Selection;
            result = new Region(s.X + form.Left, s.Y + form.Top, s.Width, s.Height).Even();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return result ?? throw new ToolException("範囲の選択を取り消しました。");
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        _start = _end = e.Location;
        _dragging = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!_dragging) return;
        _end = e.Location;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _dragging = false;
        _end = e.Location;
        if (Selection.Width >= 64 && Selection.Height >= 64) DialogResult = DialogResult.OK;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!_dragging) return;
        e.Graphics.FillRectangle(Brushes.White, Selection);
        using var pen = new Pen(Color.Red, 3);
        e.Graphics.DrawRectangle(pen, Selection);
    }
}
