// SPDX-License-Identifier: Apache-2.0
// 録画中のvtoolを、別のターミナルから操作する (Windowsの名前付きイベント)
namespace VTool;

internal sealed class RecordControl : IDisposable
{
    const string StopName = @"Local\vtool-record-stop", PauseName = @"Local\vtool-record-pause";
    readonly EventWaitHandle _stop, _pause;

    /// <summary>録画する側が作る。同時に録画できるのは1つだけ</summary>
    public RecordControl()
    {
        _stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopName, out bool created);
        if (!created)
        {
            _stop.Dispose();
            throw new ToolException("別の録画が進行中です。vtool stop で停止してから実行してください。");
        }
        _pause = new EventWaitHandle(false, EventResetMode.ManualReset, PauseName);
    }

    public bool StopRequested => _stop.WaitOne(0);
    public bool Paused => _pause.WaitOne(0);
    public void TogglePause() { if (Paused) _pause.Reset(); else _pause.Set(); }

    public void Dispose() { _stop.Dispose(); _pause.Dispose(); }

    public static void SetPaused(bool paused)
    {
        using var e = Open(PauseName);
        if (paused) e.Set(); else e.Reset();
    }

    /// <summary>停止を伝え、ファイルの保存が終わるまで待つ</summary>
    public static async Task StopAsync()
    {
        using (var e = Open(StopName)) e.Set();
        for (int i = 0; i < 600; i++)
        {
            if (!EventWaitHandle.TryOpenExisting(StopName, out var e)) return;
            e.Dispose();
            await Task.Delay(100);
        }
        throw new ToolException("停止を伝えましたが、60秒待っても録画が終わりません。");
    }

    static EventWaitHandle Open(string name) => EventWaitHandle.TryOpenExisting(name, out var e)
        ? e : throw new ToolException("録画中のvtoolがありません。");
}
