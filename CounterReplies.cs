using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using Native = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement;

namespace SentinelGoals;

// The client exposes a single mutable slot. A second reader can replace it between
// framework ticks. Capture only the response for our outstanding request, then do
// all validation, character checks, UI work and persistence on the framework thread.
internal sealed class CounterReplies : IDisposable
{
    internal sealed class Request(uint id)
    {
        private sealed record Reply(ProgressReading Reading);
        private Reply? reply;

        internal void Receive(uint row, uint current, uint maximum)
        {
            if (row == id)
                Interlocked.CompareExchange(ref reply, new Reply(new(row, current, maximum)), null);
        }

        internal ProgressReading? Take() => Interlocked.Exchange(ref reply, null)?.Reading;
    }

    private Request? active;
    private Hook<Native.Delegates.ReceiveAchievementProgress>? hook;
    internal bool Listening => hook != null;
    internal Request? Active => Volatile.Read(ref active);
    internal void Arm(uint id) => Volatile.Write(ref active, new Request(id));
    internal void Clear() => Volatile.Write(ref active, null);
    internal ProgressReading? Take() => Active?.Take();

    internal unsafe void Connect(IGameInteropProvider provider)
    {
        try
        {
            if (Native.Addresses.ReceiveAchievementProgress.Value == 0) return;
            hook = provider.HookFromAddress<Native.Delegates.ReceiveAchievementProgress>(
                Native.Addresses.ReceiveAchievementProgress.Value, Receive);
            hook.Enable();
        }
        catch
        {
            // The framework reader remains usable if the receive hook is unavailable.
            try { hook?.Dispose(); } catch { }
            hook = null;
        }
    }

    private unsafe void Receive(Native* instance, uint id, uint current, uint maximum)
    {
        // Each dispatch gets a new object. A callback still returning during a
        // reset can only publish to its old, disconnected request.
        var request = Active;
        hook!.Original(instance, id, current, maximum);
        request?.Receive(id, current, maximum);
    }

    public void Dispose()
    {
        Clear();
        hook?.Dispose();
    }
}
