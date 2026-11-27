namespace Yosuga.Server.Control;

public enum ServerState { Starting, Running, Paused, Stopping, Stopped }

public sealed class ServerLifecycle
{
    private readonly object gate = new();
    private readonly TaskCompletionSource drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ServerState state = ServerState.Starting;
    private int active;

    public ServerState State { get { lock (gate) return state; } }

    public void Start()
    {
        lock (gate)
            if (state == ServerState.Starting)
                state = ServerState.Running;
    }

    public bool SetPaused(bool paused)
    {
        lock (gate)
        {
            if (state is not (ServerState.Running or ServerState.Paused))
                return false;
            state = paused ? ServerState.Paused : ServerState.Running;
            return true;
        }
    }

    public IDisposable? TryEnter(bool isMcp)
    {
        lock (gate)
        {
            if (state != ServerState.Running && !(state == ServerState.Paused && !isMcp))
                return null;
            active++;
            return new Lease(this);
        }
    }

    public Task StopAsync()
    {
        lock (gate)
        {
            if (state != ServerState.Stopped)
            {
                state = ServerState.Stopping;
                if (active == 0) drained.TrySetResult();
            }
            return drained.Task;
        }
    }

    public void MarkStopped()
    {
        lock (gate) state = ServerState.Stopped;
    }

    private void Leave()
    {
        lock (gate)
            if (--active == 0 && state == ServerState.Stopping)
                drained.TrySetResult();
    }

    private sealed class Lease(ServerLifecycle owner) : IDisposable
    {
        private ServerLifecycle? current = owner;
        public void Dispose() => Interlocked.Exchange(ref current, null)?.Leave();
    }
}
