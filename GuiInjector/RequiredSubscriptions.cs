namespace WorldOverhaul.Injector;

internal sealed record RequiredSubscription(ulong Id, string Outcome, string Detail, int? ResultCode = null)
{
    public bool Satisfied => Outcome is "AlreadySubscribed" or "Subscribed";
}

internal sealed record SubscriptionReply(bool IoFailure, int Result, ulong Id);

internal interface ISubscriptionConnection
{
    void Pump();
    bool IsSubscribed(ulong id);
    ulong Subscribe(ulong id);
    SubscriptionReply? Poll(ulong handle);
}

internal static class RequiredSubscriptions
{
    // One total budget; a failed item does not prevent remaining requirements being checked.
    // Only this validated required set can reach Subscribe. No unsubscribe or whitelist changes.
    internal static List<RequiredSubscription> Ensure(IEnumerable<ulong> required, ISubscriptionConnection steam,
        Func<bool> expired, Action wait, Action<string>? diagnostic = null)
    {
        var ids = required.Distinct().Order().ToArray();
        if (ids.Contains(0UL)) throw new InvalidDataException("A required Workshop ID cannot be zero.");
        var results = new List<RequiredSubscription>();
        void Add(RequiredSubscription result)
        {
            results.Add(result);
            diagnostic?.Invoke($"Workshop subscription {result.Id}: outcome={result.Outcome}; resultCode={result.ResultCode}; {result.Detail}");
        }
        foreach (ulong id in ids)
        {
            steam.Pump();
            if (steam.IsSubscribed(id)) { Add(new(id,"AlreadySubscribed","Already subscribed in Steam.")); continue; }
            if (expired()) { Add(new(id,"NotAttempted","Time budget exhausted before sending request. Refresh to retry.")); continue; }
            ulong handle = steam.Subscribe(id);
            diagnostic?.Invoke($"Workshop subscription {id}: request sent; callHandle={handle}");
            if (handle == 0) { Add(new(id,"Failed","Steam returned an invalid subscription call handle.")); continue; }
            SubscriptionReply? reply = null;
            while (!expired())
            {
                steam.Pump(); reply = steam.Poll(handle);
                if (reply != null) break;
                wait();
            }
            if (reply == null || reply.IoFailure)
                Add(new(id,"Unknown",$"Steam did not confirm the request (callbackReceived={reply != null}; ioFailure={reply?.IoFailure}). It may still complete; refresh to recheck."));
            else if (reply.Id != id)
                Add(new(id,"Unknown",$"Steam returned Workshop {reply.Id} instead of {id}; subscription not confirmed."));
            else if (reply.Result != 1)
                Add(new(id,"Failed",$"Steam rejected subscription (EResult {reply.Result}).",reply.Result));
            else
                Add(new(id,"Subscribed","Steam confirmed subscription. Download/installation may still be pending."));
        }
        return results;
    }
}
