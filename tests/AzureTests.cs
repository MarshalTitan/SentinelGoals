using System.Text.Json;

namespace SentinelGoals;

internal static class AzureTests
{
    public static void Run(Action<bool,string> check)
    {
        const long now = 1850102000;
        const ulong id = 77;
        var azure = new AzureAchievements();
        string Payload(ulong who = id, long at = now, uint row = 2209, bool? done = true, int version = 1) =>
            JsonSerializer.Serialize(new
            {
                Version = version, ObservedUnix = at, CharacterKey = AzureAchievements.Key(who),
                Achievements = new[] { new { Id = row, Name = "Achievement", Hint = "Met", Done = done } }
            });

        check(AzureAchievements.Key(id) == "3E2D36AC010F2E1A6CE3C2F972DC56FBC13C5FEB981DFBF7A927AF4B39955B9A",
            "Azure uses the same character key on both sides");
        check(azure.Refresh(id, now, () => Payload()) && azure.Contains(2209) && !azure.Contains(2208),
            "Azure membership includes only the supplied achievement IDs");
        check(!azure.Refresh(id, now + 1, () => Payload(done: null)) && azure.Contains(2209),
            "Unknown Azure unlock status cannot change native progress or membership");
        check(azure.Refresh(id, now + 2, () => Payload(row: 2210)) && azure.Contains(2210) && !azure.Contains(2209),
            "A new Azure list invalidates browser results");
        check(azure.Refresh(id + 1, now + 2, () => Payload()) && !azure.Available,
            "A character change within the same polling interval rejects the previous snapshot");
        check(azure.Refresh(id, now + 10, () => Payload()) && azure.Available &&
            azure.Refresh(id, now + 11, () => Payload()) && !azure.Available,
            "Azure snapshots expire after ten seconds");
        foreach (var invalid in new[] { null, "", "{", "{}", Payload(who: 88), Payload(at: now + 1),
                     Payload(row: 0), Payload(version: 2), new string('x', 512001) })
        {
            azure.Refresh(id, now, () => Payload(), true);
            if (!azure.Refresh(id, now, () => invalid, true) || azure.Available)
                throw new InvalidOperationException("Unexpected Azure membership from unavailable data");
        }
        check(!azure.Available, "Unavailable or incompatible Azure responses clear the filter");
        azure.Refresh(id, now, () => Payload(), true);
        check(azure.Refresh(id, now + 1, () => throw new InvalidOperationException()) && !azure.Available,
            "A disconnected Azure provider leaves no stale results");
        azure.Refresh(id, now, () => Payload(), true);
        check(azure.Refresh(0, now, () => Payload()) && !azure.Available, "Logout drops Azure membership");
    }
}
