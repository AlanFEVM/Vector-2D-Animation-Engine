using System.Collections.Concurrent;

namespace VectorAnimationEngine;

// Keep the composition, camera, textures and Stage alive across samples and loop wraps.
// The UI requests one frame at a time. It never waits on the render thread while painting.
internal sealed class V2DPlayerSession : IAsyncDisposable
{
    private readonly BlockingCollection<(int Index, TaskCompletionSource<Bitmap> Result)> _requests = new(1);
    private readonly Task _worker;

    internal V2DPlayerSession(Func<V2DPlayerSession, Task> start) => _worker = start(this);

    internal int Serve(Func<int, Bitmap> render, DubbingTimeline? _)
    {
        var count = 0;
        foreach (var (index, result) in _requests.GetConsumingEnumerable())
        {
            try
            {
                result.SetResult(render(index));
                count++;
            }
            catch (Exception ex)
            {
                result.SetException(ex);
                break;
            }
        }
        return count;
    }

    internal async Task<Bitmap> ReadAsync(int index)
    {
        var result = new TaskCompletionSource<Bitmap>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_requests.TryAdd((index, result)))
            throw new InvalidOperationException("The preview already has a pending frame.");
        // Initialization can fail before the render loop receives its first request.
        await Task.WhenAny(result.Task, _worker).ConfigureAwait(false);
        if (!result.Task.IsCompleted)
        {
            await _worker.ConfigureAwait(false);
            throw new InvalidOperationException("The preview renderer stopped.");
        }
        return await result.Task.ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        _requests.CompleteAdding();
        try { await _worker.ConfigureAwait(false); }
        finally { _requests.Dispose(); }
    }
}
