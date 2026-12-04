namespace Cobble.Services;

/// <summary>Only one Cobble runs at a time. A second launch wakes the running box instead of starting another.</summary>
public static class SingleInstance
{
    private const string MutexName = @"Local\Cobble.Singleton";
    private const string ShowEventName = @"Local\Cobble.ShowBox";

    // Held for the life of the process; releasing it would let a second copy start.
    private static Mutex? _mutex;

    public static bool TryBecomePrimary()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool created);
        return created;
    }

    public static void SignalRunningInstance()
    {
        try
        {
            using var show = EventWaitHandle.OpenExisting(ShowEventName);
            show.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // The first copy is shutting down; nothing to wake.
        }
    }

    public static EventWaitHandle CreateShowListener() =>
        new(false, EventResetMode.AutoReset, ShowEventName);
}
