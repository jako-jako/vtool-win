// SPDX-License-Identifier: Apache-2.0
// 画面録画: GDIで画面を取得し、Windows標準のH.264エンコーダーでMP4にする
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace VTool;

internal sealed unsafe class ScreenGrabber : IDisposable
{
    readonly Region _r;
    readonly nint _screen, _mem, _bitmap, _old;
    readonly byte* _bits;

    readonly ClickEffect? _click;

    public ScreenGrabber(Region r, ClickEffect? click)
    {
        _click = click;
        _r = r;
        _screen = GetDC(0);
        _mem = CreateCompatibleDC(_screen);
        // 高さを負にすると、上から下に並ぶ
        var info = new BitmapInfo { Size = 40, Width = r.Width, Height = -r.Height, Planes = 1, BitCount = 32 };
        _bitmap = CreateDIBSection(_screen, ref info, 0, out nint bits, 0, 0);
        if (_bitmap == 0) throw new ToolException("画面取得の準備に失敗しました。範囲が大きすぎないか確認してください。");
        _bits = (byte*)bits;
        _old = SelectObject(_mem, _bitmap);
    }

    public byte[] Grab(int x, int y)
    {
        if (!BitBlt(_mem, 0, 0, _r.Width, _r.Height, _screen, x, y, 0x00CC0020))
            throw new ToolException("画面を取得できません。PCがロックされていないか確認してください。");
        _click?.Draw(_mem, new System.Drawing.Point(x, y));
        DrawCursor(x, y);
        GdiFlush();
        return Core.ToNv12(_bits, _r.Width, _r.Height);
    }

    void DrawCursor(int x, int y)
    {
        var c = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref c) || c.Flags != 1) return;
        if (!GetIconInfo(c.Cursor, out var icon)) return;
        DrawIconEx(_mem, c.X - x - icon.HotX, c.Y - y - icon.HotY, c.Cursor, 0, 0, 0, 0, 3);
        if (icon.Mask != 0) DeleteObject(icon.Mask);
        if (icon.Color != 0) DeleteObject(icon.Color);
    }

    public void Dispose()
    {
        SelectObject(_mem, _old);
        DeleteObject(_bitmap);
        DeleteDC(_mem);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant, Colors;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct CursorInfo { public int Size, Flags; public nint Cursor; public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    struct IconInfo { public int IsIcon, HotX, HotY; public nint Mask, Color; }

    [DllImport("user32.dll")] static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] static extern bool GetIconInfo(nint icon, out IconInfo info);
    [DllImport("user32.dll")] static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, int step, nint brush, int flags);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
}

internal static class Recorder
{
    /// <param name="position">コマごとの左上の位置。nullを返すと録画を終える</param>
    public static async Task RecordAsync(Region r, Func<(int X, int Y)?> position, int fps, TimeSpan? limit, StorageFile output, ClickEffect? click, Func<bool> paused, CancellationToken stop)
    {
        using var grabber = new ScreenGrabber(r, click);

        var raw = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Nv12, (uint)r.Width, (uint)r.Height);
        raw.FrameRate.Numerator = (uint)fps;
        raw.FrameRate.Denominator = 1;
        raw.PixelAspectRatio.Numerator = 1;
        raw.PixelAspectRatio.Denominator = 1;

        var source = new MediaStreamSource(new VideoStreamDescriptor(raw)) { BufferTime = TimeSpan.Zero, CanSeek = false };
        var clock = new Stopwatch();
        long last = -1;
        Exception? failure = null;

        source.Starting += (_, e) => e.Request.SetActualStartPosition(TimeSpan.Zero);
        source.SampleRequested += async (_, e) =>
        {
            var request = e.Request;
            var deferral = request.GetDeferral();
            try
            {
                clock.Start();
                if (paused())
                {
                    // 時計ごと止めるので、再開後の映像は途切れずにつながる
                    clock.Stop();
                    while (paused() && !stop.IsCancellationRequested) await Task.Delay(20);
                    clock.Start();
                }
                long next = last + 1;
                var wait = TimeSpan.FromSeconds((double)next / fps) - clock.Elapsed;
                if (wait > TimeSpan.Zero) await Task.Delay(wait);
                // 処理が遅れたら、その分のコマを飛ばして実時間に合わせる
                next = Math.Max(next, (long)(clock.Elapsed.TotalSeconds * fps));
                var time = TimeSpan.FromSeconds((double)next / fps);
                if (stop.IsCancellationRequested || time >= limit) return; // サンプルなし = 録画終了
                if (position() is not { } at) return;
                var sample = MediaStreamSample.CreateFromBuffer(grabber.Grab(at.X, at.Y).AsBuffer(), time);
                sample.Duration = TimeSpan.FromSeconds(1.0 / fps);
                request.Sample = sample;
                last = next;
            }
            catch (Exception ex) { failure = ex; } // サンプルなしで終了させ、後で報告する
            finally { deferral.Complete(); }
        };

        var profile = Editor.Mp4Profile((uint)r.Width, (uint)r.Height, (uint)fps, 1);
        profile.Audio = null;

        timeBeginPeriod(1);
        try
        {
            using var stream = await output.OpenAsync(FileAccessMode.ReadWrite);
            var job = await new MediaTranscoder { HardwareAccelerationEnabled = true }
                .PrepareMediaStreamSourceTranscodeAsync(source, stream, profile);
            if (!job.CanTranscode) throw new ToolException($"録画を開始できません: {job.FailureReason}");
            await job.TranscodeAsync();
        }
        finally { timeEndPeriod(1); }

        if (failure != null) throw new ToolException($"録画が途中で止まりました: {failure.Message}");
        if (last < 0) throw new ToolException("1コマも録画されませんでした。");
    }

    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
}
