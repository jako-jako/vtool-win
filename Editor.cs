// SPDX-License-Identifier: Apache-2.0
// 結合・分割・切り出し・字幕の焼き込み (Windows.Media.Editing)
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using Windows.Media.Editing;
using Windows.Media.Effects;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace VTool;

internal static class Editor
{
    public static MediaEncodingProfile Mp4Profile(uint width, uint height, uint fpsNum, uint fpsDen)
    {
        if (fpsNum == 0 || fpsDen == 0) (fpsNum, fpsDen) = (30, 1);
        var p = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        p.Video.Width = width & ~1u;
        p.Video.Height = height & ~1u;
        p.Video.FrameRate.Numerator = fpsNum;
        p.Video.FrameRate.Denominator = fpsDen;
        p.Video.Bitrate = (uint)Math.Clamp(0.12 * width * height * fpsNum / fpsDen, 2_000_000, 50_000_000);
        return p;
    }

    static MediaEncodingProfile ProfileOf(MediaClip clip)
    {
        var v = clip.GetVideoEncodingProperties();
        return Mp4Profile(v.Width, v.Height, v.FrameRate.Numerator, v.FrameRate.Denominator);
    }

    public static async Task<MediaClip> OpenAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        try { return await MediaClip.CreateFromFileAsync(file); }
        catch (Exception e) { throw new ToolException($"動画を開けません: {Path.GetFileName(path)} ({e.Message})"); }
    }

    static async Task RenderAsync(MediaComposition c, StorageFile output, MediaEncodingProfile profile)
    {
        var job = c.RenderToFileAsync(output, MediaTrimmingPreference.Precise, profile);
        job.Progress = (_, percent) => Console.Error.Write($"\r処理中 {percent,3:0}%");
        var reason = await job;
        Console.Error.WriteLine();
        if (reason != TranscodeFailureReason.None) throw new ToolException($"書き出しに失敗しました: {reason}");
    }

    public static async Task ConcatAsync(IEnumerable<string> inputs, StorageFile output)
    {
        var c = new MediaComposition();
        foreach (var path in inputs) c.Clips.Add(await OpenAsync(path));
        await RenderAsync(c, output, ProfileOf(c.Clips[0])); // 1本目のサイズとfpsに揃える
    }

    public static async Task CutAsync(string input, TimeSpan start, TimeSpan? end, Region? region, StorageFile output)
    {
        var clip = await OpenAsync(input);
        var length = clip.OriginalDuration;
        var stop = end is { } e && e < length ? e : length;
        if (start >= stop) throw new ToolException("開始位置が終了位置か動画の長さを超えています。");
        clip.TrimTimeFromStart = start;
        clip.TrimTimeFromEnd = length - stop;
        var c = new MediaComposition();
        c.Clips.Add(clip);
        var profile = ProfileOf(clip);
        if (region is { } r)
        {
            uint w = profile.Video.Width, h = profile.Video.Height;
            if (r.Width < 64 || r.Height < 64) throw new ToolException("範囲は64x64以上にしてください。");
            if (r.X < 0 || r.Y < 0 || r.X + r.Width > w || r.Y + r.Height > h)
                throw new ToolException($"範囲が動画の外に出ています。動画のサイズ: {w}x{h}");
            profile = Mp4Profile((uint)r.Width, (uint)r.Height, profile.Video.FrameRate.Numerator, profile.Video.FrameRate.Denominator);
            await CropAsync(input, start, stop, r, output, profile);
            return;
        }
        await RenderAsync(c, output, profile);
    }

    /// <summary>MediaClipにこのエフェクトを付けると書き出しが失敗する (0xC00DA7FC) ので、MediaTranscoderを使う</summary>
    static async Task CropAsync(string input, TimeSpan start, TimeSpan stop, Region r, StorageFile output, MediaEncodingProfile profile)
    {
        var crop = new VideoTransformEffectDefinition
        {
            CropRectangle = new Windows.Foundation.Rect(r.X, r.Y, r.Width, r.Height),
            OutputSize = new Windows.Foundation.Size(r.Width, r.Height),
        };
        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true, TrimStartTime = start, TrimStopTime = stop };
        transcoder.AddVideoEffect(crop.ActivatableClassId, true, crop.Properties);
        var job = await transcoder.PrepareFileTranscodeAsync(await StorageFile.GetFileFromPathAsync(input), output, profile);
        if (!job.CanTranscode) throw new ToolException($"書き出しに失敗しました: {job.FailureReason}");
        var work = job.TranscodeAsync();
        work.Progress = (_, percent) => Console.Error.Write($"\r処理中 {percent,3:0}%");
        await work;
        Console.Error.WriteLine();
    }

    public static async Task SubtitleAsync(string input, List<Cue> cues, string font, double sizePercent, StorageFile output)
    {
        var clip = await OpenAsync(input);
        var profile = ProfileOf(clip);
        int w = (int)profile.Video.Width, h = (int)profile.Video.Height;
        var c = new MediaComposition();
        c.Clips.Add(clip);
        var layer = new MediaOverlayLayer();
        var temp = Directory.CreateTempSubdirectory("vtool");
        try
        {
            int n = 0;
            foreach (var cue in cues.Where(x => x.Start < clip.OriginalDuration))
            {
                var end = cue.End < clip.OriginalDuration ? cue.End : clip.OriginalDuration;
                var png = Path.Combine(temp.FullName, $"{n++}.png");
                var size = DrawText(cue.Text, font, w, h, sizePercent, png);
                var image = await MediaClip.CreateFromImageFileAsync(await StorageFile.GetFileFromPathAsync(png), end - cue.Start);
                var place = new Windows.Foundation.Rect((w - size.Width) / 2.0, h * 0.95 - size.Height, size.Width, size.Height);
                layer.Overlays.Add(new MediaOverlay(image, place, 1.0) { Delay = cue.Start });
            }
            c.OverlayLayers.Add(layer);
            await RenderAsync(c, output, profile);
        }
        finally
        {
            try { temp.Delete(true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>黒い帯に白文字の字幕画像を作る</summary>
    static Size DrawText(string text, string font, int w, int h, double percent, string path)
    {
        float px = (float)Math.Max(8, h * percent / 100);
        int pad = (int)(px * 0.35);
        using var f = new Font(font, px, FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center };
        SizeF m;
        using (var probe = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(probe))
            m = g.MeasureString(text, f, (int)(w * 0.9), format);
        var size = new Size(((int)Math.Ceiling(m.Width) + pad * 2 + 1) & ~1, ((int)Math.Ceiling(m.Height) + pad * 2 + 1) & ~1);
        using var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString(text, f, Brushes.White, new RectangleF(pad, pad, size.Width - pad * 2, size.Height - pad * 2), format);
        }
        bmp.Save(path, ImageFormat.Png);
        return size;
    }
}
