// SPDX-License-Identifier: Apache-2.0
// 拡大率の扱いは app.manifest で指定するので、ここでは何もしない
namespace System.Windows.Forms
{
    internal enum HighDpiMode { PerMonitorV2 }
    internal static class CompatForms
    {
        extension(Application) { public static bool SetHighDpiMode(HighDpiMode mode) => true; }
    }
}
