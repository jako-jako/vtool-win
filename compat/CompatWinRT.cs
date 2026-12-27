// SPDX-License-Identifier: Apache-2.0
// WindowsのAPI (WinRT) を await できるようにする。
// .NET Framework付属の変換機能は、Windows SDKがないとコンパイルできないので使わない
using System.Runtime.CompilerServices;
using Windows.Foundation;
using Windows.Security.Cryptography;
using Windows.Storage.Streams;

namespace VTool;

internal static class CompatWinRT
{
    public static TaskAwaiter GetAwaiter(this IAsyncAction op)
    {
        var done = New<bool>();
        op.Completed = (o, s) => Finish(done, s, () => { o.GetResults(); return true; });
        return ((Task)done.Task).GetAwaiter();
    }
    public static TaskAwaiter GetAwaiter<P>(this IAsyncActionWithProgress<P> op)
    {
        var done = New<bool>();
        op.Completed = (o, s) => Finish(done, s, () => { o.GetResults(); return true; });
        return ((Task)done.Task).GetAwaiter();
    }
    public static TaskAwaiter<T> GetAwaiter<T>(this IAsyncOperation<T> op)
    {
        var done = New<T>();
        op.Completed = (o, s) => Finish(done, s, o.GetResults);
        return done.Task.GetAwaiter();
    }
    public static TaskAwaiter<T> GetAwaiter<T, P>(this IAsyncOperationWithProgress<T, P> op)
    {
        var done = New<T>();
        op.Completed = (o, s) => Finish(done, s, o.GetResults);
        return done.Task.GetAwaiter();
    }

    public static IBuffer AsBuffer(this byte[] bytes) => CryptographicBuffer.CreateFromByteArray(bytes);

    static TaskCompletionSource<T> New<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    static void Finish<T>(TaskCompletionSource<T> done, AsyncStatus status, Func<T> result)
    {
        if (status == AsyncStatus.Canceled) { done.SetCanceled(); return; }
        try { done.SetResult(result()); } // 失敗していれば、ここで例外になる
        catch (Exception e) { done.SetException(e); }
    }
}
