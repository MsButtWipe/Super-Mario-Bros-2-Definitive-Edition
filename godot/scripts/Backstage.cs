using System;
using System.Threading;
using System.Threading.Tasks;

namespace Smb2Godot;

/// <summary>
/// Work in the background that uses the engine, such as making pictures. It
/// has to end before the game closes, as the engine is gone after that.
/// </summary>
public static class Backstage
{
    private const int LongestWait = 5000;

    private static readonly CancellationTokenSource Closing = new();
    private static Task _work = Task.CompletedTask;

    public static CancellationToken Token => Closing.Token;

    /// <summary>Only from the main thread. The work has to call <see cref="Check"/> often.</summary>
    public static Task<T> Run<T>(Func<T> work)
    {
        var task = Task.Run(work, Token);
        _work = Task.WhenAll(_work, task);
        return task;
    }

    /// <summary>Ends the work here if the game is closing.</summary>
    public static void Check() => Token.ThrowIfCancellationRequested();

    public static void Close()
    {
        Closing.Cancel();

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
