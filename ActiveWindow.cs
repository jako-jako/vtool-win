// SPDX-License-Identifier: Apache-2.0
// 最前面のウィンドウを録画対象にする
using System.Runtime.InteropServices;

namespace VTool;

internal sealed class ActiveWindow
{
    readonly nint _hwnd;
    Region _last;

    ActiveWindow(nint hwnd, Region region) => (_hwnd, _last) = (hwnd, region);

    /// <summary>録画開始時の位置とサイズ</summary>
    public Region Region => _last;

    public static ActiveWindow Find()
    {
        nint hwnd = GetForegroundWindow();
        if (hwnd == 0 || IsIconic(hwnd) || Bounds(hwnd) is not { } region)
            throw new ToolException("アクティブなウィンドウが見つかりません。");
        return new ActiveWindow(hwnd, region.Even());
    }

    /// <summary>現在の左上の位置。最小化中は直前の位置、閉じられていればnull</summary>
    public (int X, int Y)? Position()
    {
        if (!IsWindow(_hwnd)) return null;
        if (!IsIconic(_hwnd) && Bounds(_hwnd) is { } r) _last = r;
        return (_last.X, _last.Y);
    }

    static Region? Bounds(nint hwnd)
    {
        // GetWindowRectは見えない枠を含むので、見た目どおりの範囲(9)を使う
        if (DwmGetWindowAttribute(hwnd, 9, out var r, Marshal.SizeOf<Rect>()) != 0) return null;
        return new Region(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(nint hwnd);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out Rect value, int size);
}
