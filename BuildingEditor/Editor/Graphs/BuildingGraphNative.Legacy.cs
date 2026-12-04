using System.Runtime.InteropServices;

namespace WorldOverhaul.BuildingEditor.Graphs;

internal static partial class BuildingGraphNative
{
    [StructLayout(LayoutKind.Sequential)] internal struct LegacyCounts
    {
        Header header; internal uint Doors, Bays, Points;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct LegacyRules
    {
        Header header; internal byte StationNotBlock, NotFlip; ushort reserved;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct LegacyDoor
    {
        Header header; internal uint Index, Use; internal GraphPoint Center, Inner;
        internal byte AllowPass; internal nint Source;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct LegacyBay
    {
        Header header; internal uint Kind, Index; internal GraphPoint Stop, Turn; internal nint Source;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct LegacyPoint
    {
        Header header; internal uint Kind; internal int Bay; internal GraphPoint Position; internal nint Source;
    }
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_read_legacy_xml([In] byte[] xml, uint byteCount, out nint graph, [Out] byte[] error, uint errorSize);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    internal static extern int wobg_read_definition_ini([MarshalAs(UnmanagedType.LPStr)] string path, out nint graph, [Out] byte[] notes, uint notesSize, [Out] byte[] error, uint errorSize);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_legacy_counts(nint graph, ref LegacyCounts output);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_legacy_rules(nint graph, ref LegacyRules output);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_legacy_door_at(nint graph, uint index, ref LegacyDoor output);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_legacy_bay_at(nint graph, uint index, ref LegacyBay output);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_legacy_point_at(nint graph, uint index, ref LegacyPoint output);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_legacy_create([MarshalAs(UnmanagedType.LPUTF8Str)] string building, out nint graph);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_legacy_add_door(nint graph, in LegacyDoor row);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_legacy_add_bay(nint graph, in LegacyBay row);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_legacy_add_point(nint graph, in LegacyPoint row);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_legacy_set_rules(nint graph, in LegacyRules rules);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    internal static extern int wobg_write_legacy(nint graph, [MarshalAs(UnmanagedType.LPStr)] string path, [Out] byte[] error, uint errorSize);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern void wobg_free_legacy(nint graph);
}
