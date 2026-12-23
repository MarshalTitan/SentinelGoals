using System.Text.Json;
using SentinelGoals;

internal static class PinTests
{
    public static void Run(Action<bool,string> check)
    {
        var settings = new Settings { OverlayRows=1 };
        using var f = new Feature(settings,()=>{},null,null,null,null,null,null,null,null,null);
        check(f.PinSettings("set:{\"ShareHud\":true}") == "", "No sharing without a character");
        f.SelectCharacter(1);
        var b=f.Book!;
        int d=Goal.Day;
        b.Goals.Add(new Goal { Name="Private label", RowName="Example achievement", Source=Counter.Achievement,
            Row=100, Pinned=true, FirstDay=d, NumericAchievement=true, Current=12, Target=20, Daily=new(){{d,3}} });
        b.Goals.Add(new Goal { Name="Private manual", Pinned=true, Source=Counter.Manual });
        b.Goals.Add(new Goal { Name="Archived goal", Pinned=true, Archived=true });
        for(int i=0;i<13;i++)b.Goals.Add(new Goal { Pinned=true, Source=Counter.Fish });
        f.Publish();
        check(f.ReadPins()=="" && !settings.Overlay,"Sharing and overlay default off");
        f.PinSettings("set:{\"ShareHud\":true}");
        var json=f.ReadPins();
        using var doc=JsonDocument.Parse(json);
        var rows=doc.RootElement;
        check(rows.GetArrayLength()==10 && rows[0].GetProperty("Title").GetString()=="Example achievement" &&
            rows[0].GetProperty("Today").GetInt32()==3 && rows[0].GetProperty("Target").GetInt32()==20 &&
            rows[1].GetProperty("Today").ValueKind==JsonValueKind.Null && !json.Contains("Private") &&
            !settings.Overlay,"Named pins with measured values and independent tracker limit");
        check(!Feature.EncodePins(b,d+1).Contains("\"Today\":3"),"Never repeat yesterday's gain");
        f.PinSettings("set:{\"ShareLabels\":true,\"Enabled\":true}");
        check(settings.Overlay && f.ReadPins().Contains("Private label") && !f.ReadPins().Contains("Archived goal") &&
            !f.Summary().Contains("Private"),"Explicit local label sharing leaves Hub summary private");
        var capture=f.PinSettings("capture");
        check(capture=="{\"Enabled\":true}" && f.PinSettings("set:{\"Enabled\":false,\"Extra\":true}")=="" &&
            f.PinSettings("set:{\"Enabled\":true,\"Enabled\":false}")=="" && settings.Overlay,"Safe overlay backup and atomic IPC");
        f.Command("overlay");
        check(!settings.Overlay && f.ReadPins().Contains("Private label"),"Small tracker works without the floating window");
        f.SelectCharacter(2);
        check(f.ReadPins()=="" && f.PinSettings("set:"+capture)!="" && settings.Overlay &&
            !f.Book!.ShareHud && !f.Book.ShareHudLabels,"Character switch clears pins and restores only visibility");
        f.SelectCharacter(1);
        check(f.ReadPins().Length>0,"Character preferences restored");
        f.PinSettings("set:{\"ShareHud\":false}");
        check(f.ReadPins()=="" && settings.Overlay,"Revoking HUD sharing keeps Pinned goals visible");
    }
}
