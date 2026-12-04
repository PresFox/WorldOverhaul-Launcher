using System.Runtime.InteropServices;

namespace WorldOverhaul.Injector;

internal static class RequiredSubscriptionTests
{
    private sealed class FakeSteam : ISubscriptionConnection
    {
        public HashSet<ulong> Existing = [];
        public List<ulong> Sent = [];
        public Func<ulong,ulong> Start = id => id;
        public Func<ulong,SubscriptionReply?> Reply = id => new(false,1,id);
        public int Pumps;
        public void Pump() => Pumps++;
        public bool IsSubscribed(ulong id) => Existing.Contains(id);
        public ulong Subscribe(ulong id) { Sent.Add(id); return Start(id); }
        public SubscriptionReply? Poll(ulong handle) => Reply(handle);
    }
    public static void Run()
    {
        static void Check(bool ok,string message) { if (!ok) throw new Exception("Required subscriptions: " + message); }
        Check(Marshal.SizeOf<SteamInventory.SubscribeResult>() == 16 && Marshal.OffsetOf<SteamInventory.SubscribeResult>("Id").ToInt32() == 8,"Windows callback layout");
        var steam = new FakeSteam { Existing = [10,99] };
        int waits = 0;
        steam.Reply = id => waits == 0 ? null : new(false,1,id);
        var result = RequiredSubscriptions.Ensure([10,20,20],steam,() => false,() => waits++);
        Check(steam.Sent.SequenceEqual(new ulong[]{20}) && result.Count == 2,"only missing distinct required IDs sent; unrelated subscription untouched");
        Check(result[0].Outcome == "AlreadySubscribed" && result[1].Outcome == "Subscribed" && waits == 1 && steam.Pumps >= 3,"asynchronous success requires result");
        steam.Existing.Add(20); steam.Sent.Clear();
        Check(RequiredSubscriptions.Ensure([10,20],steam,() => false,() => {}).All(x => x.Outcome == "AlreadySubscribed") && steam.Sent.Count == 0,"repeat check is idempotent");
        Check(RequiredSubscriptions.Ensure([],steam,() => false,() => {}).Count == 0 && steam.Sent.Count == 0,"empty required list is no-op");
        foreach (var reply in new[]{ new SubscriptionReply(false,15,30),new SubscriptionReply(true,1,30),new SubscriptionReply(false,1,123) })
        {
            steam = new FakeSteam { Reply = _ => reply };
            result = RequiredSubscriptions.Ensure([30],steam,() => false,() => {});
            Check(!result.Single().Satisfied,"denial, IO error and mismatched ID cannot report success");
        }
        steam = new FakeSteam { Start = id => id == 30 ? 0 : id };
        result = RequiredSubscriptions.Ensure([30,40],steam,() => false,() => {});
        Check(result[0].Outcome == "Failed" && result[1].Satisfied,"invalid call does not stop later required item");
        steam = new FakeSteam { Reply = _ => null }; waits = 0;
        result = RequiredSubscriptions.Ensure([30,40],steam,() => waits >= 2,() => waits++);
        Check(result[0].Outcome == "Unknown" && result[1].Outcome == "NotAttempted" && steam.Sent.SequenceEqual(new ulong[]{30}),"total timeout preserves unknown outcome and prevents later requests");
        steam = new FakeSteam();
        try { RequiredSubscriptions.Ensure([30,0],steam,() => false,() => {}); throw new Exception("Accepted zero ID"); }
        catch (InvalidDataException) { Check(steam.Sent.Count == 0,"validate entire set before mutation"); }
        Console.WriteLine("PASS: required subscriptions: existing/missing, duplicate/empty lists, delayed success, denial, IO failure, callback ID mismatch, invalid handle, timeout, repeat check and Windows callback ABI. Fake Steam only.");
    }
}
