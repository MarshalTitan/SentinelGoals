using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SentinelGoals;

// Azure supplies membership only. AchievementWatch remains the sole source
// of game counters and unlocks. No IPC payload is saved to the journal.
internal sealed class AzureAchievements
{
    internal const int JobFilter = -1;
    internal const string Channel = "Sentinel.SentinelAzure.Progress.v1";

    private sealed record Entry(uint Id);
    private sealed record Snapshot(int Version, string? CharacterKey, long ObservedUnix, Entry?[]? Achievements);

    private readonly HashSet<uint> ids = [];
    private ulong owner;
    private long observed, lastRead;

    internal bool Available => ids.Count > 0;
    internal bool Contains(uint id) => ids.Contains(id);

    internal bool Reset()
    {
        bool changed = Available;
        ids.Clear();
        owner = 0;
        observed = lastRead = 0;
        return changed;
    }

    // Called only while the Azure filter is visible. Recheck character and
    // expiry every frame even when the next IPC poll is still pending.
    internal bool Refresh(ulong character, long now, Func<string?> read, bool force = false)
    {
        if (character == 0) return Reset();
        bool changed = false;
        if (owner != character)
        {
            changed = Reset();
            owner = character;
        }
        if (!force && now == lastRead && (!Available || Fresh(observed, now)))
            return changed;
        lastRead = now;

        Snapshot? data = null;
        try
        {
            if (read() is { Length: > 0 and <= 512_000 } json)
                data = JsonSerializer.Deserialize<Snapshot>(json);
        }
        catch (Exception) { /* Missing provider or unreadable snapshot. */ }

        if (data is not { Version: 1, Achievements.Length: > 0 and <= 2048 } ||
            !Fresh(data.ObservedUnix, now) || data.CharacterKey != Key(character) ||
            data.Achievements.Any(row => row == null || row.Id == 0))
        {
            changed |= Available;
            ids.Clear();
            return changed;
        }

        observed = data.ObservedUnix;
        var incoming = data.Achievements.Select(row => row!.Id).ToHashSet();
        if (ids.SetEquals(incoming)) return changed;
        ids.Clear();
        ids.UnionWith(incoming);
        return true;
    }

    private static bool Fresh(long timestamp, long now) =>
        timestamp > 0 && timestamp <= now && timestamp >= now - 10;

    internal static string Key(ulong id) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes($"SentinelAzure/{id:X16}")));
}
