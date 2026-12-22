using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using Dalamud.Bindings.ImGui;
using Item = Lumina.Excel.Sheets.Item;
using TerritoryType = Lumina.Excel.Sheets.TerritoryType;
using SentinelCore.Ipc;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGoals;

internal sealed partial class Feature
{
    private ICallGateProvider<string>? sharedRoadmap, itemNeeds;
    private PlanningPort? planning;
    private AchievementInfo[][]? roads;
    private string roadsSearch="";
    private string? cachedQuery;
    private AchievementInfo[][] foundChains=[];
    private int roadsOffset,heatOffset;
    private uint inspect;
    private int reserveItem, reserveQuantity;
    private readonly Dictionary<uint,string> expansions=[];
    private IEnumerator<int>? buildExpansions;
    private int roadMode;
    internal void ConnectPlanning(IDalamudPluginInterface pi,IDataManager sheets,Action reveal)
    {
        planning=new(pi,"SentinelGoals",GoalsAdvice,id=>ReadyForSync() &&
            sheets.GetExcelSheet<Item>().GetRowOrDefault(id) is { } item && PrepareItem(item.Name.ExtractText(),reveal),
            ()=>JsonSerializer.Serialize(new{settings.OverlayRows,settings.ReserveMinutes}), RestoreRoadmap);
        try
        {
            sharedRoadmap=pi.GetIpcProvider<string>("Sentinel.SentinelGoals.Roadmap.v1");
            sharedRoadmap.RegisterFunc(()=>ReadyForSync() && Book!=null?JsonSerializer.Serialize(Roadmap.Shared(Book)):"[]");
        } catch {}
        try
        {
            itemNeeds=pi.GetIpcProvider<string>("Sentinel.SentinelGoals.Needs.v1");
            itemNeeds.RegisterFunc(()=>ReadyForSync() && Book!=null?JsonSerializer.Serialize(Roadmap.Needs(Book)):"{}");
        } catch {}
    }

    internal bool RestoreRoadmap(string json,bool apply)
    {
        try
        {
            using var d=JsonDocument.Parse(json);
            var el=d.RootElement;
            if(el.ValueKind!=JsonValueKind.Object || el.EnumerateObject().Count()!=2 ||
               !el.TryGetProperty("OverlayRows",out var row) || !row.TryGetInt32(out var rows) || rows is <1 or >6 ||
               !el.TryGetProperty("ReserveMinutes",out var time) || !time.TryGetInt32(out var minutes) || minutes is <0 or >120)return false;
            if(apply){settings.OverlayRows=rows;settings.ReserveMinutes=minutes;Changed();}
            return true;
        }
        catch(JsonException){return false;}
        catch(InvalidOperationException){return false;}
    }
    private IEnumerable<ActivityOffer> GoalsAdvice()
    {
        if(!ReadyForSync() || Book is not {} j || achievements is not { Built:true,Completed:not null } a)yield break;
        var current=Context();
        var goals=j.Active.Where(x=>x.Achievement).DistinctBy(x=>x.Row).ToDictionary(x=>x.Row);
        var candidates=a.Catalog.Values.Where(x=>AchievementPlan.Classify(x)==Availability.Current &&
                Completion(a,j,x.Id,goals.GetValueOrDefault(x.Id))==false)
            .Select(x=>(Row:x,Activity:AchievementPlan.Activity(x),Goal:goals.GetValueOrDefault(x.Id),Reading:a.Readings.GetValueOrDefault(x.Id)))
            .Where(x=>x.Activity!=Pursuit.Other || x.Goal!=null || x.Reading.Valid);
        var groups=candidates.GroupBy(x=>x.Activity).ToArray();
        var ranked=groups.SelectMany(g=>g.Select(x=>(x.Row,x.Goal,Rank:AchievementPlan.Rank(x.Row,g.Key,current,x.Goal,x.Reading,1))))
            .Where(x=>x.Rank.JobUnlocked!=false).OrderByDescending(x=>x.Goal?.Pinned==true).ThenByDescending(x=>x.Rank.Score);
        foreach(var (row,goal,rank) in ranked.Take(64))
        {
            static string Safe(string value)=>new(value.Where(ch=>!char.IsControl(ch)).Take(155).ToArray());
            var deadline=goal?.DueDay>0?new DateTimeOffset(DateOnly.FromDayNumber(goal.DueDay).ToDateTime(TimeOnly.MaxValue),TimeSpan.Zero).ToUnixTimeSeconds():0;
            yield return new("Achievement",Safe(row.Name),Safe(rank.Reason),Safe(row.Reward),Planner.Minutes(rank.Activity),
                goal?.Pinned==true?65:25,Math.Clamp(rank.Score,1,100),RowId:row.Id,DeadlineUtc:deadline<=DateTimeOffset.UtcNow.ToUnixTimeSeconds()?0:deadline,
                Territory:rank.Here?client?.TerritoryType??0:0,Job:rank.OnJob?(uint)current.Job:0);
        }
    }

    private IEnumerable<int> IndexRegions(AchievementWatch a)
    {
        if(data==null)yield break;
        Dictionary<string,HashSet<string>> places=new(StringComparer.OrdinalIgnoreCase);
        foreach(var t in data.GetExcelSheet<TerritoryType>())
        {
            var area=t.PlaceName.ValueNullable?.Name.ExtractText()??"";
            var exp=t.ExVersion.ValueNullable?.Name.ExtractText()??"";
            if(area.Length>=5 && exp.Length>0)
            {
                if(!places.TryGetValue(area,out var set))places[area]=set=[];
                set.Add(exp);
            }
            yield return 1;
        }
        var named=places.Where(x=>x.Value.Count==1).Select(x=>(Place:x.Key,Era:x.Value.First())).ToArray();
        foreach(var row in a.Catalog.Values)
        {
            var eras=named.Where(x=>row.Requirement.Contains(x.Place,StringComparison.OrdinalIgnoreCase))
                .Select(x=>x.Era).Distinct().Take(2).ToArray();
            if(eras.Length==1)expansions[row.Id]=eras[0];
            yield return 1;
        }
    }

    private void Roadmaps(ObsidianCanvas c,Journal j)
    {
        float w=c.Width,y=28;
        c.Text("Achievement roadmaps",4,y,27,w-173,bold:true);
        if(c.Button("issueRoad","Report Issue",w-158,5,154,42) && pluginInterface!=null)
            openStatus=PlanningPort.Report(pluginInterface,"SentinelGoals")?"Opened Rewind.":"Rewind unavailable.";
        if(achievements is not {Built:true} a){Empty(c,"Reading achievements","Open Achievements and sync your log.");return;}
        if(roads==null){roads=Roadmap.Group(a.Catalog.Values);buildExpansions=IndexRegions(a).GetEnumerator();}
        y+=44;
        if(Choose(c,3,y,w-7,"roadMode",ref roadMode,["Progression chains","Forecasts & records","Completion calendar","Expansion areas"]))roadsOffset=0;
        y+=54;
        void Line(string message,uint? color=null)
        {
            c.Text(message,6,y+19,19,w-12,color??Silver);
            y+=38;
        }
        if(roadMode==2)
        {
            var end=day-heatOffset;
            if(c.Button("earlierDays","Earlier",5,y,130,40))heatOffset=Math.Min(heatOffset+84,3654);
            if(heatOffset>0 && c.Button("laterDays","Later",145,y,130,40))heatOffset-=Math.Min(84,heatOffset);
            y+=48;
            Line($"Native unlocks · {Stamp(end-83)} – {Stamp(end)} UTC",Mint);
            var counts=Roadmap.Calendar(j,end);
            float step=Math.Min((w-16)/12,53);
            for(int i=0;i<84;i++)
            {
                float x=6+(11-i/7)*step,top=y+(6-i%7)*step;
                int n=counts[i];
                c.Fill(x,top,step-4,step-4,n==0?Panel:n==1?Muted:n<5?Mint:Gold,4);
                c.Text(n==0?"·":n.ToString(),x,top+step/2-2,16,step-4,n is >1?Panel:Ink,align:.5f);
                if(ImGui.IsMouseHoveringRect(c.Origin+new System.Numerics.Vector2(x,top)*c.Scale,
                    c.Origin+new System.Numerics.Vector2(x+step,top+step)*c.Scale))
                    ImGui.SetTooltip($"{Stamp(end-i)} · {n} observed");
            }
            y+=7*step+12;
            Line("Blank days can include time offline. Scanned unlocks have no earned date.");
            foreach(var g in j.NativeDates.Where(p=>p.Value<=end&&p.Value>end-84).OrderByDescending(p=>p.Value).Take(50))
                Line($"{Stamp(g.Value)} · {a.Catalog.GetValueOrDefault(g.Key)?.Name??"#"+g.Key}");
        }
        else if(roadMode==3)
        {
            Line("Area matches only · based on names in achievement requirements.",Mint);
            if(buildExpansions!=null)Line("Matching areas…");
            foreach(var group in expansions.GroupBy(p=>p.Value).OrderBy(g=>g.Key))
            {
                int earned=group.Count(x=>j.Earned.Contains(x.Key));
                Line($"{group.Key} · {earned}/{group.Count()} confirmed"+(a.Completed==null?" · log pending":$" · {(double)earned/group.Count():P1}"));
            }
            Line($"{a.Catalog.Count-expansions.Count} entries have no unique area match.");
            Line("Rarity unavailable · no population data supplied by the game.");
        }
        else if(roadMode==1)
        {
            Line("Tracked objectives · fastest measured pace first",Mint);
            var active=j.Active.Where(x=>x.Achievement && !x.Done && a.Catalog.TryGetValue(x.Row,out var info) &&
                AchievementPlan.Classify(info)==Availability.Current).ToArray();
            string Eta(int? eta)=>eta.HasValue?Stamp(eta.Value):"Need more history";
            if(active.Length==0)Line("Track a current achievement to compare its pace.");
            Line("28-day records count simultaneous gains by day. They may come from separate runs.");

            foreach(var group in active.GroupBy(x=>AchievementPlan.Activity(a.Catalog[x.Row])).OrderByDescending(g=>g.Count()))
            {
                Line($"{Planner.Activities[(int)group.Key]} · {group.Count()} possible objectives · ~{Planner.Minutes(group.Key)} min per session",Ink);
                var gain=Roadmap.CoProgress(group,day);
                Line($"{gain.Active} days with gains · {gain.Together} days with multiple gains · best {gain.Record} goals in one day");
            }
            foreach(var g in active.OrderBy(g=>Roadmap.Forecast(g,day,j.Plans.GetValueOrDefault(g.Row))??int.MaxValue))
            {
                var p=j.Plans.GetValueOrDefault(g.Row);
                var row=a.Catalog[g.Row];
                Line($"{row.Name} · {g.Figure}",Ink);
                Line($"Estimated · {Eta(Roadmap.Forecast(g,day,p))}   ·   double pace · {Eta(Roadmap.Forecast(g,day,p,2))}");
                Line($"Best observed daily change · {g.Daily.Values.DefaultIfEmpty().Max()}   ·   Set observed caps in Chains");
            }
        }
        else
        {
            c.Cursor(5,y);ImGui.SetNextItemWidth((w-12)*c.Scale);
            if(ImGui.InputTextWithHint("##roadSearch","Search titles, requirements or IDs",ref roadsSearch,120)){inspect=0;roadsOffset=0;}
            y+=50;
            Line("Related titles are grouped by category and job. Check each requirement.",Muted);
            if(cachedQuery!=roadsSearch)
            {
                cachedQuery=roadsSearch;
                foundChains=roadsSearch.Length==0?roads:roads.Where(g=>g.Any(r=>r.Matches(roadsSearch,null,0,Prize.None))).ToArray();
            }
            var rows=foundChains;
            int from=Math.Clamp(roadsOffset,0,Math.Max(0,rows.Length-1));
            foreach(var chain in rows.Skip(from).Take(6))
            {
                var current=chain.FirstOrDefault(r=>!j.Earned.Contains(r.Id) && AchievementPlan.Classify(r)==Availability.Current)
                    ??chain.FirstOrDefault(r=>!j.Earned.Contains(r.Id))??chain[^1];
                int done=chain.Count(x=>j.Earned.Contains(x.Id));
                if(c.Button("chain"+chain[0].Id,$"{done}/{chain.Length} · {current.Name}",4,y,w-8,42,
                    color:done==chain.Length?Mint:Ink))inspect=inspect==chain[0].Id?0:chain[0].Id;
                y+=51;
                if(inspect!=chain[0].Id)continue;
                var tools=AchievementPlan.Tools(AchievementPlan.Activity(current),current.Id);
                Line(tools.Length==0?"No supporting plugin identified":string.Join(" · ",tools));
                Line($"Final reward · {chain[^1].Reward}",Gold);
                foreach(var r in chain)
                {
                    var g=j.Active.FirstOrDefault(x=>x.Achievement&&x.Row==r.Id);
                    var earned=Completion(a,j,r.Id,g);
                    var stateText=earned==true?"Complete":earned==null?"Unconfirmed":AchievementPlan.Classify(r)!=Availability.Current?
                        "Incomplete":r.Id==current.Id?"Current milestone":"Future";
                    DrawGameIcon(c,r.RewardIcon>0?r.RewardIcon:r.Icon,6,y+21,38,ObsidianIcon.Star);
                    c.Text($"{r.Name} · {stateText} · {AchievementPlan.Label(r)}",56,y+21,20,w-62,earned==true?Mint:Silver);
                    y+=49;
                    Line(r.Requirement);Line(r.Reward,Gold);
                    if(g==null)
                    {
                        if(a.Readings.GetValueOrDefault(r.Id) is {Valid:true} reading)
                            Line($"{reading.Current}/{reading.Required} · {reading.Required-reading.Current} remaining");
                        if(c.Button("trackRoad"+r.Id,"Track",5,y,137,38))Track(r,j);
                        y+=45;continue;
                    }
                    Line(g.HasValue?$"{g.Figure} · {g.Remaining} remaining":g.Figure);
                    if(!j.Plans.TryGetValue(g.Row,out var options))options=new();
                    bool Store()
                    {
                        j.Plans[g.Row]=options;
                        Changed(false);return true;
                    }
                    bool share=options.Shared;
                    c.Cursor(5,y);
                    if(ImGui.Checkbox($"Share ID with Duo (also requires friend consent)##{r.Id}",ref share))
                    {
                        if(!share || Roadmap.Shared(j).Length<12){options.Shared=share;Store();}
                    }
                    y+=43;
                    if(earned==true)continue;
                    int daily=options.PerDay,weekly=options.PerWeek;
                    c.Cursor(5,y);ImGui.SetNextItemWidth(155*c.Scale);
                    if(ImGui.InputInt($"Daily cap · 0 off##{r.Id}",ref daily)){options.PerDay=Math.Clamp(daily,0,Goal.Max);Store();}
                    y+=42;c.Cursor(5,y);ImGui.SetNextItemWidth(155*c.Scale);
                    if(ImGui.InputInt($"Weekly cap · 0 off##{r.Id}",ref weekly)){options.PerWeek=Math.Clamp(weekly,0,Goal.Max);Store();}
                    y+=42;
                    Line($"Inventory reservation · {(options.Item==0?"none":$"#{options.Item} × {options.Reserved}")}");
                    c.Cursor(5,y);ImGui.SetNextItemWidth(155*c.Scale);
                    ImGui.InputInt($"Item ID##{r.Id}",ref reserveItem);y+=42;
                    c.Cursor(5,y);ImGui.SetNextItemWidth(155*c.Scale);
                    ImGui.InputInt($"Required quantity##{r.Id}",ref reserveQuantity);y+=43;
                    if(c.Button("assign"+r.Id,"Set reservation",5,y,189,39) && reserveItem>0 && reserveQuantity>0 &&
                       data?.GetExcelSheet<Item>().GetRowOrDefault((uint)reserveItem) is { } stock && !stock.Name.IsEmpty)
                    {options.Item=(uint)reserveItem;options.Reserved=Math.Min(Goal.Max,reserveQuantity);Store();}
                    if(c.Button("clear"+r.Id,"Remove",210,y,135,39)){options.Reserved=0;options.Item=0;Store();}
                    y+=47;
                }
            }
            if(rows.Length>6){Pager(c.At(0,y,w,58),rows.Length,ref roadsOffset,6,"roads");y+=60;}
        }
        c.At(0,0,w,y+22).Finish();
    }
}
