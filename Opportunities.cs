using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using SentinelCore.Ipc;

namespace SentinelGoals;

// One sorted snapshot per character and game reading. Page boundaries apply after
// the activity and reward predicates. Text in the wire model always comes from
// game rows or the planner, never a user's title, checklist or personal notes.
internal sealed class OpportunityIndex
{
    private sealed record Candidate(AchievementInfo Row, Recommendation Rank, bool Pinned,int Due,bool Suggested);
    private Candidate[] all=[];
    private Dictionary<string,Candidate[]> categories=[];
    private readonly Dictionary<(string,int),ActivityOffer[]> pages=[];
    private uint job,territory;
    private int revision=-1;
    private long expires;
    private Journal? owner;

    public void Clear()
    {
        revision=-1;owner=null;all=[];categories.Clear();pages.Clear();
    }

    internal static bool Includes(string category,Pursuit activity,Prize reward)=>category switch
    {
        "Achievement"=>true,
        "Mount"=>(reward&Prize.Mount)!=0,
        "Collection"=>activity==Pursuit.Sightseeing || (reward&(Prize.Title|Prize.Minion|Prize.Mount))!=0,
        "PvP"=>activity==Pursuit.PvP,
        "Azure"=>activity==Pursuit.BlueMage,
        "Leve"=>activity==Pursuit.Battleleves,
        "Craft"=>activity==Pursuit.Crafting,
        "Gather"=>activity==Pursuit.Gathering,
        "Map"=>activity==Pursuit.TreasureMaps,
        "Fishing"=>activity==Pursuit.Fishing,
        "Hunt"=>activity==Pursuit.Hunts,
        _=>false
    };

    internal ActivityOffer[] Get(AchievementWatch watch,Journal book,uint activeJob,uint area,Func<PlayerContext> readContext,
        string category,int page,bool defaults=false)
    {
        if(page<0 || page>int.MaxValue/64 || !watch.Built || watch.Completed==null ||
            !ActivityOffer.Categories.Contains(category))return [];
        long now=Environment.TickCount64;
        if(owner!=book || watch.Revision!=revision || activeJob!=job || area!=territory || now>=expires)
        {
            Clear();
            var current=readContext();
            var goals=book.Active.Where(x=>x.Achievement).DistinctBy(x=>x.Row).ToDictionary(x=>x.Row);
            var ranked=new List<Candidate>();
            foreach(var row in watch.Catalog.Values)
            {
                var goal=goals.GetValueOrDefault(row.Id);
                if(row.Id==0 || AchievementPlan.Classify(row)!=Availability.Current ||
                    Feature.Completion(watch,book,row.Id,goal)!=false)continue;
                var activity=AchievementPlan.Activity(row);
                var sample=watch.Readings.GetValueOrDefault(row.Id);
                var rank=AchievementPlan.Rank(row,activity,current,goal,sample,1);
                if(rank.JobUnlocked==false)continue;
                ranked.Add(new(row,rank,goal?.Pinned==true,goal?.DueDay??0,
                    row.Leve || activity!=Pursuit.Other || goal!=null || sample.Valid));
            }
            all=ranked.OrderByDescending(x=>x.Pinned).ThenByDescending(x=>x.Rank.Score).ThenBy(x=>x.Row.Id).ToArray();
            revision=watch.Revision;owner=book;job=activeJob;territory=area;expires=now+15000;
        }

        string key=defaults?"default":category;
        if(!categories.TryGetValue(key,out var filtered))
            categories[key]=filtered=all.Where(x=>defaults ? x.Suggested :
                category=="Leve" && x.Row.Leve || Includes(category,x.Rank.Activity,x.Row.Prizes)).ToArray();
        if(page*64>=filtered.Length)return [];
        if(pages.TryGetValue((key,page),out var cached))return cached;
        var list=new List<ActivityOffer>(64);
        var stamp=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        for(int i=page*64;i<filtered.Length && list.Count<64;i++)
        {
            var candidate=filtered[i];var row=candidate.Row;var rank=candidate.Rank;
            var deadline=candidate.Due>0 && candidate.Due<=DateOnly.MaxValue.DayNumber?
                new DateTimeOffset(DateOnly.FromDayNumber(candidate.Due).ToDateTime(TimeOnly.MaxValue),TimeSpan.Zero).ToUnixTimeSeconds():0;
            list.Add(new(category,Safe(row.Name),Safe(rank.Reason),Safe(row.Reward),Planner.Minutes(rank.Activity),
                candidate.Pinned?65:25,Math.Clamp(rank.Score,1,100),RowId:row.Id,DeadlineUtc:deadline<=stamp?0:deadline,
                Territory:rank.Here?area:0,Job:rank.OnJob?job:0));
        }
        return pages[(key,page)]=list.ToArray();
    }

    private static string Safe(string text)
    {
        var value=new string(text.Where(c=>!char.IsControl(c)).Take(155).ToArray());
        if(value.Length>0 && char.IsHighSurrogate(value[^1]))value=value[..^1];
        return string.IsNullOrWhiteSpace(value)?"Unavailable":value;
    }
}

internal sealed partial class Feature
{
    private readonly OpportunityIndex offers=new();
    private ICallGateProvider<string,int,string>? opportunityProvider;
    private ICallGateProvider<uint,bool>? achievementLink;
    private uint directRow;
    private void ConnectOpportunities(IDalamudPluginInterface pi,Action reveal)
    {
        try
        {
            opportunityProvider=pi.GetIpcProvider<string,int,string>("Sentinel.SentinelGoals.Opportunities.v1");
            opportunityProvider.RegisterFunc((category,page)=>
            {
                try{return ActivityOffer.Encode(GetOffers(category,page));}catch{return "[]";}
            });
        }catch{}
        try
        {
            achievementLink=pi.GetIpcProvider<uint,bool>("Sentinel.SentinelGoals.Achievement.v1");
            achievementLink.RegisterFunc(id=>
            {
                try{return ReadyForSync() && FocusAchievement(id,reveal);}catch{return false;}
            });
        }catch{}
    }
    private ActivityOffer[] GetOffers(string category,int page,bool defaults=false)
    {
        if(!ReadyForSync() || Book is not {} j || achievements is not { Built:true,Completed:not null } a)return [];
        return offers.Get(a,j,player?.ClassJob.RowId??0,client?.TerritoryType??0,Context,category,page,defaults);
    }
    internal bool FocusAchievement(uint id,Action reveal)
    {
        if(id==0 || Book==null || achievements is not { Built:true } a || !a.Catalog.ContainsKey(id))return false;
        ResetBrowser();
        group=state=jobIndex=reward=offset=order=0;scope=1;
        filter=id.ToString();expanded=directRow=id;
        settings.Page=5;
        reveal();
        return true;
    }
}
