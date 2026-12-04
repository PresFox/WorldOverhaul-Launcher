namespace WorldOverhaul.Injector;

internal static class ConstructionDeltaPreservationTests
{
    internal static void Run()
    {
        static void Check(bool condition,string message){if(!condition)throw new IOException(message);}
        static void Reject(Action action,string message){try{action();}catch(IOException){return;}throw new IOException(message);}
        RoadPhase Phase(double amount)=>new("P","SEGMENT_LENGTH",1,"",new(){{"gravel",amount}});
        const string original="$PHASE P\n$SHOW 1\n$COST_RESOURCE gravel 100 # manual\n";
        var structure=Phase(2) with {Basis="NATIVE_SEGMENT_QUANTITY",Occurrence=0};
        Check(RoadLayoutDraft.ApplyRecipeDelta(original,[structure],[structure.Scale(2)],"\n")==original.Replace("100 #","102 #"),"Bound structural phase lost its implicit native amount basis.");
        const string gated="$PHASE P\n$SHOW 1\n$ACTIVE_FROM_YEAR 1940\n$ACTIVE_BEFORE_YEAR 1980\n$FUTURE_PHASE_DATA retained\n$COST_RESOURCE gravel 40 # gated\n";
        string result=RoadLayoutDraft.ApplyRecipeDelta(original+gated,[Phase(2)],[Phase(5)],"\n");
        Check(result==original.Replace("100 #","103 #")+gated,"Ungated contribution changed a year-gated phase.");
        Reject(()=>RoadLayoutDraft.ApplyRecipeDelta(original+original,[Phase(2)],[Phase(5)],"\n"),"Ambiguous repeated phases were silently adjusted.");
        result=RoadLayoutDraft.ApplyRecipeDelta(original+original,[Phase(2) with {Occurrence=1}],[Phase(5) with {Occurrence=1}],"\n");
        Check(result==original+original.Replace("100 #","103 #"),"Bound repeated-phase occurrence changed the wrong phase.");
        Reject(()=>RoadLayoutDraft.ApplyRecipeDelta(original.Replace("100 #","1 #"),[Phase(5)],[Phase(2)],"\n"),"Insufficient subtraction silently clamped or spilled.");
        Reject(()=>RoadLayoutDraft.ApplyRecipeDelta(gated,[Phase(5)],[Phase(2)],"\n"),"Missing ungated phase consumed a gated phase.");
        string discounted=original.Replace("100 #","1 #")+gated;
        Check(RoadLayoutDraft.ApplyRecipeDelta(discounted,[Phase(5)],[Phase(2)],"\n",limitToAuthoredAmounts:true)==discounted.Replace("gravel 1 #","gravel 0 #"),
            "An underfunded footpath cost consumed another phase.");
        Check(RoadLayoutDraft.ApplyRecipeDelta(gated,[Phase(5)],[Phase(2)],"\n",limitToAuthoredAmounts:true)==gated,
            "An absent footpath contribution changed an authored phase.");
        var multi=Phase(2) with {Shows=["1","2"],ActiveFromYear="1940",ActiveBeforeYear="1980"};
        string multiple=multi.Write("\r\n");
        result=RoadLayoutDraft.ApplyRecipeDelta(multiple,[multi],[multi.Scale(2)],"\r\n");
        Check(result==multiple.Replace("gravel 2","gravel 4"),"Multiple SHOW or year gates were lost.");
        result=RoadLayoutDraft.ApplyRecipeDelta(original,[],[multi],"\n");
        Check(result==original+multi.Write("\n"),"Appended phase lost its full signature.");
        Reject(()=>RoadLayoutDraft.ApplyRecipeDelta(original+"$COST_RESOURCE gravel 5\n",[Phase(2)],[Phase(5)],"\n"),"Repeated resource rows were guessed.");
        Check(RoadLayoutDraft.ApplyRecipeDelta(gated,[multi],[multi],"\n")==gated,"Unchanged recipe was rewritten.");
        Console.WriteLine("PASS: construction phase signatures, years, repeated SHOW/phase/resource rows, exact occurrence and all-or-nothing subtraction.");
    }
}
