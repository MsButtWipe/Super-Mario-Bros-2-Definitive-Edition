using Godot;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Smb2Godot;

/// <summary>
/// Work in the background that uses the engine, such as making pictures. It
/// has to end before the game closes, as the engine is gone after that.
/// </summary>
public static class Backstage
{
    private const int LongestWait = 5000, WebSlice = 5; // milliseconds

    private static readonly CancellationTokenSource Closing = new();
    private static readonly Stopwatch Slice = new();
    private static Task _work = Task.CompletedTask;

    public static CancellationToken Token => Closing.Token;

    /// <summary>Only from the main thread. The work has to call <see cref="Check"/> often.</summary>
    public static Task<T> Run<T>(Func<Task<T>> work)
    {
        var task = WebPage.Is ? Later(work) : Task.Run(work, Token);
        _work = Task.WhenAll(_work, task);
        return task;
    }

    /// <summary>
    /// Ends the work here if the game is closing. A browser has no background,
    /// so there the work goes on in the next frame when it took long enough.
    /// </summary>
    public static ValueTask Check()
    {
        Token.ThrowIfCancellationRequested();
        return WebPage.Is && Slice.ElapsedMilliseconds >= WebSlice ? new(NextFrame()) : ValueTask.CompletedTask;
    }

    private static async Task<T> Later<T>(Func<Task<T>> work)
    {
        await NextFrame();
        return await work();
    }

    private static async Task NextFrame()
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        Slice.Restart();
    }

    public static void Close()
    {
        Closing.Cancel();

        if (WebPage.Is)
        {
            return; // nothing can wait there
        }

        try
        {
            _work.Wait(LongestWait);
        }
        catch (AggregateException)
        {
            // Stopped, as it should be, or failed, which has been told already.
        }
    }
}
