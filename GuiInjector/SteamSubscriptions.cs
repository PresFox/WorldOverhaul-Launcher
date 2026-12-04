using System.Runtime.InteropServices;

namespace WorldOverhaul.Injector;

internal static partial class SteamInventory
{
    // Valve RemoteStorageSubscribePublishedFileResult_t: callback 1300+13;
    // Windows pack(8), EResult at 0, PublishedFileId_t at 8, sizeof=16.
    // Unsubscribe uses RemoteStorageUnsubscribePublishedFileResult_t, callback
    // 1300+15, with the same EResult/PublishedFileId_t pack(8) layout.
    // See launcher research report for SDK links and the pinned DLL exports.
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    internal struct SubscribeResult { public int Result; public ulong Id; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate ulong SubscribeCall(nint self, ulong id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool CompletedCall(nint self, ulong handle, [MarshalAs(UnmanagedType.I1)] out bool failed);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)]
    private delegate bool ResultCall(nint self, ulong handle, out SubscribeResult result, int size, int callback,
        [MarshalAs(UnmanagedType.I1)] out bool failed);

    private sealed class NativeSubscriptions : ISubscriptionConnection
    {
        private readonly nint ugc, utils;
        private readonly Action pump;
        private readonly Func<ulong,bool> isSubscribed;
        private readonly SubscribeCall subscribe;
        private readonly int callback;
        private readonly CompletedCall completed;
        private readonly ResultCall result;
        public NativeSubscriptions(nint library, nint ugc, nint utils, Action pump, Func<ulong,bool> isSubscribed, bool remove = false)
        {
            this.ugc = ugc; this.utils = utils; this.pump = pump; this.isSubscribed = isSubscribed;
            T Export<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library,name));
            subscribe = Export<SubscribeCall>(remove ? "SteamAPI_ISteamUGC_UnsubscribeItem" : "SteamAPI_ISteamUGC_SubscribeItem");
            callback = remove ? 1315 : 1313;
            completed = Export<CompletedCall>("SteamAPI_ISteamUtils_IsAPICallCompleted");
            result = Export<ResultCall>("SteamAPI_ISteamUtils_GetAPICallResult");
        }
        public void Pump() => pump();
        public bool IsSubscribed(ulong id) => isSubscribed(id);
        public ulong Subscribe(ulong id) => subscribe(ugc,id);
        public SubscriptionReply? Poll(ulong handle)
        {
            bool done = completed(utils,handle,out bool failed);
            if (failed) return new(true,0,0);
            if (!done) return null;
            bool read = result(utils,handle,out var data,Marshal.SizeOf<SubscribeResult>(),callback,out failed);
            return new(!read || failed,data.Result,data.Id);
        }
    }
}
