using System.Diagnostics;

namespace WorldOverhaul.Injector;

internal static class RetiredSubscriptions
{
    internal static void Remove(IEnumerable<ulong> ids,ISubscriptionConnection steam,TimeSpan timeout)
    {
        var timer=Stopwatch.StartNew();
        foreach(ulong id in ids.Distinct().Order()) {
            steam.Pump();if(!steam.IsSubscribed(id))continue;
            if(timer.Elapsed>=timeout)throw new IOException("Timed out removing previous branch subscriptions. Resync to retry.");
            ulong handle=steam.Subscribe(id); // Adapter invokes UnsubscribeItem for this connection.
            if(handle==0)throw new IOException("Steam rejected unsubscribe request for "+id);
            SubscriptionReply? reply=null;
            while(timer.Elapsed<timeout) {steam.Pump();reply=steam.Poll(handle);if(reply!=null)break;Thread.Sleep(50);}
            if(reply==null||reply.IoFailure||reply.Id!=id||reply.Result!=1)throw new IOException($"Steam did not confirm removal of previous branch item {id}. Resync to retry.");
            SessionLog.Current?.Write("Previous branch subscription removed: "+id);
        }
    }
}
