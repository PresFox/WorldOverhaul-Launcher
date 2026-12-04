namespace WorldOverhaul.Injector;
internal static class InfrastructureCountTests
{
    internal static void Run(string output,string? runtime)
    {
        string root=Path.Combine(output,"counts-fixture"),rails=Path.Combine(root,"rails");Directory.CreateDirectory(rails);
        string[] texts=["$INTERNAL_NAME a\n#$DISABLED\n", "$INTERNAL_NAME b\n$MAX_SPEED 150\n$DISABLED # later flag\n", "$INTERNAL_NAME c\n$disabled\n", "$INTERNAL_NAME d\n$DISABLED bad-value\n", "$RAIL_CLASS_PROFILE CONVENTIONAL\n", "$INTERNAL_NAME_SUFFIX fake\n", "$INTERNAL_NAME e // inline\n$ICON bad/../../path.png\n", "$INTERNAL_NAME \n$INTERNAL_NAME duplicate\n"];
        for(int i=0;i<texts.Length;i++)File.WriteAllText(Path.Combine(rails,i+".ini"),texts[i]);
        File.WriteAllText(Path.Combine(rails,"ignored.ini.bak"),"$INTERNAL_NAME backup");
        var full=InfrastructureDefinitions.Read(root,"rails");var count=InfrastructureDefinitions.Count(root,"rails");
        if(count.Total!=full.Count||count.Enabled!=full.Count(d=>!d.Disabled&&d.Error==null)||count!=(2,5))throw new Exception("Lightweight count differs from full catalogue.");
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        try{InfrastructureDefinitions.Count(root,"rails",cancel.Token);throw new Exception("Cancelled scan continued.");}catch(OperationCanceledException){}
        if(runtime!=null){
            string installed=Path.Combine(runtime,"config/infrastructure");long scanMs=0,fullMs=0;int total=0;
            foreach(var family in InfrastructureDefinitions.Families){var timer=System.Diagnostics.Stopwatch.StartNew();var scanned=InfrastructureDefinitions.Count(installed,family.Id);scanMs+=timer.ElapsedMilliseconds;timer.Restart();var definitions=InfrastructureDefinitions.Read(installed,family.Id);fullMs+=timer.ElapsedMilliseconds;if(scanned.Total!=definitions.Count||scanned.Enabled!=definitions.Count(d=>!d.Disabled&&d.Error==null))throw new Exception("Installed count mismatch: "+family.Id);total+=scanned.Total;}
            Console.WriteLine($"Installed read-only count comparison: {total} definitions; lightweight {scanMs} ms; full catalogue {fullMs} ms. Warm-cache timing, not UI latency.");
        }
        Console.WriteLine("PASS: count parity, commented/late/case-insensitive disabled flags, profiles/backups excluded, malformed flags and cancellation.");
    }
}
