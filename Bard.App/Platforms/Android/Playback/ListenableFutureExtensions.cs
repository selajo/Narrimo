using AndroidX.Core.Content;
using Google.Common.Util.Concurrent;

namespace Bard.App.Playback;

internal static class ListenableFutureExtensions
{
    /// <summary>
    /// Macht aus einem Guava-ListenableFuture einen awaitbaren Task (Callback auf dem Main-Thread).
    /// </summary>
    public static Task<Java.Lang.Object?> AsTask(this IListenableFuture future, Android.Content.Context context)
    {
        var tcs = new TaskCompletionSource<Java.Lang.Object?>();
        future.AddListener(
            new Java.Lang.Runnable(() =>
            {
                try
                {
                    tcs.SetResult(future.Get());
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            }),
            ContextCompat.GetMainExecutor(context));
        return tcs.Task;
    }
}
