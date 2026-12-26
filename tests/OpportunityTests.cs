using SentinelCore.Ipc;

namespace SentinelGoals;

internal static class OpportunityTests
{
    internal static void Run(Action<bool,string> check)
    {
        var options=new Settings();
        using var feature=new Feature(options,()=>{},null,null,null,null,null,null,null,null,null);
        feature.SelectCharacter(11);
        var book=feature.Book!;
        var log=feature.achievements=new(null!,null!,null!);
        for(uint i=1;i<=134;i++)
            log.Catalog[i]=new(i,"Title "+i,"Complete X",0,"Battle","Reward",0,i==90?Prize.Mount:Prize.None,
                0,null,10,i<=65?2u:9u);
        log.Catalog[11]=log.Catalog[11] with {CategoryId=36, CounterKey=19, SheetTarget=50};
        log.Catalog[12]=log.Catalog[12] with {CategoryId=36, CounterKey=179, SheetTarget=50};
        log.Catalog[13]=log.Catalog[13] with {CategoryId=36, CounterKey=18, SheetTarget=50};
        log.Catalog[14]=log.Catalog[14] with {CategoryId=52, CounterKey=142, SheetTarget=50};
        log.Catalog[133]=log.Catalog[133] with {Kind=13};
        log.Catalog[134]=log.Catalog[134] with {Jobs=4};
        book.Goals.Add(new Goal{Row=5,Name="Private",Source=Counter.Achievement,Pinned=true});
        log.BuiltIndex();
        int reads=0;
        PlayerContext Context(){reads++;return new(1,2,"");}
        var index=new OpportunityIndex();
        ActivityOffer[] Page(string category,int page)=>index.Get(log,book,1,145,Context,category,page);
        check(Page("Achievement",0).Length==0 && reads==0,"No ranked offers without confirmed completion flags");
        log.PublishCompletions([132]);
        var first=Page("Achievement",0);
        var second=Page("Achievement",1);
        var last=Page("Achievement",2);
        check(first.Length==64 && second.Length==64 && last.Length==3 &&
            first.Concat(second).Concat(last).Select(x=>x.RowId).ToHashSet().SetEquals(Enumerable.Range(1,131).Select(x=>(uint)x)),
            "All eligible IDs page exactly once across rank boundaries");
        check(Page("Leve",0).Select(offer=>offer.RowId).ToHashSet().SetEquals(new uint[]{11,12,13,14}) &&
            Page("Craft",0) is [{RowId:11}] && Page("Gather",0) is [{RowId:12}],
            "Leve opportunities include tradecraft, fieldcraft and company rows without losing original categories");
        var pvp=Page("PvP",0);
        check(pvp.Length==64 && pvp.All(x=>x.RowId>=66 && x.Category=="PvP") && Page("PvP",1).Length==2,
            "Category eligibility precedes the 64-row limit");
        check(Page("Mount",0) is [{RowId:90,Category:"Mount"}] && Page("Collection",0) is [{RowId:90}],
            "Mount preference requires reward evidence");
        check(ReferenceEquals(pvp,Page("PvP",0)) && reads==1 && Page("PvP",-1).Length==0 &&
            Page("Other",1).Length==0 && Page("PvP",int.MaxValue).Length==0,"Reject invalid paging and reuse ranking");
        check(!ActivityOffer.Encode(first).Contains("Private") && first[0].RowId==5,"Respect pinned goals without private text");
        log.Remember(90);
        check(Page("Mount",0).Length==0 && reads==2,"New completions invalidate eligibility");
        var other=new Journal();other.Earned.Add(91);
        check(index.Get(log,other,1,145,Context,"PvP",0).All(x=>x.RowId!=91) && reads==3,"No ranking reuse across characters");
        int opened=0;
        check(!feature.FocusAchievement(999,()=>opened++) && feature.FocusAchievement(43,()=>opened++) &&
            options.Page==5 && opened==1 && book.Goals.Count==1 && log.Pending==0,"Open a real achievement without tracking or inspecting a counter");
        feature.SelectCharacter(0);
        check(!feature.FocusAchievement(43,()=>opened++),"No external view after logout");
    }
}
