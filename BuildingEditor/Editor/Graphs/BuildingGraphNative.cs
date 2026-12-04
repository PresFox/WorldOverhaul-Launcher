using System.Runtime.InteropServices;
using System.Text;

namespace WorldOverhaul.BuildingEditor.Graphs;

// x64, cdecl. Structures mirror the versioned layout in building_graph.h.
internal static partial class BuildingGraphNative
{
    const string Library = "buildingGraph";
    const CallingConvention Call = CallingConvention.Cdecl;

    static BuildingGraphNative()
    {
        NativeLibrary.SetDllImportResolver(typeof(BuildingGraphNative).Assembly, (name, _, _) =>
        {
            if (name != Library) return IntPtr.Zero;
            // The standalone exe is at the package root. The launcher's managed entry assembly lives in include/.
            string path = Path.Combine(AppContext.BaseDirectory, "include", "buildingGraph.dll");
            if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, "buildingGraph.dll");
            return NativeLibrary.Load(path);
        });
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Header { internal uint Version, Size; }
    internal static unsafe T Initialize<T>() where T : unmanaged
    {
        T value = default;
        *(Header*)&value = new Header { Version = 1, Size = (uint)sizeof(T) };
        return value;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Counts
    {
        Header header; internal uint Levels, Doors, Places, Nodes, Lanes;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Level
    {
        Header header; internal nint Id; internal double Height, Clearance;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Door
    {
        Header header; internal uint Index, Use; internal GraphPoint Position;
        internal double DirX, DirZ; internal nint Level; internal int PassWith;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Place
    {
        Header header; internal nint Id, Node; internal uint Arrival, Departure;
        internal double FacingX, FacingZ; internal GraphPoint Stop, Turn;
        internal nint Entry, Exit; internal uint EntryCount, ExitCount;
        internal nint EntryDoors; internal uint EntryDoorCount; uint reserved;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Node
    {
        Header header; internal nint Id; internal GraphPoint Position; internal nint Level;
        internal uint Role; internal int DoorIndex; internal nint Place; internal uint Capacity; internal nint Source;
        internal uint Control, MoveCount; internal nint Moves;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Move
    {
        internal nint From, To; uint fromLane, toLane; internal uint Priority; uint reserved;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Lane
    {
        Header header; internal nint Id, From, To; uint fromNode, toNode; internal nint Points;
        internal uint PointCount; internal double Width, Speed, Clearance; internal nint Vehicles;
        internal uint Arrival, Departure; internal double Length;
    }

    internal delegate int ReadRow<T>(nint graph, uint index, ref T destination) where T : unmanaged;

    internal static T WithLibrary<T>(Func<T> operation)
    {
        try { return operation(); }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            throw new IOException("Unable to load the x64 building graph library supplied with the editor. " + ex.Message, ex);
        }
    }

    internal static string Text(nint pointer) => Marshal.PtrToStringUTF8(pointer) ?? "";

    internal static string Message(byte[] buffer, int status)
    {
        int length = Array.IndexOf(buffer, (byte)0);
        return length > 0 ? Encoding.UTF8.GetString(buffer, 0, length) : $"Building graph library returned status {status}.";
    }

    internal static void Require(int status)
    {
        if (status != 0) throw new InvalidDataException($"Invalid building graph record (status {status}).");
    }

    internal static IReadOnlyList<TResult> Rows<TRow, TResult>(nint graph, uint count, ReadRow<TRow> readRow,
        Func<TRow, TResult> convert) where TRow : unmanaged
    {
        var result = new TResult[checked((int)count)];
        for (uint i = 0; i < count; ++i)
        {
            var row = Initialize<TRow>();
            Require(readRow(graph, i, ref row));
            result[i] = convert(row);
        }
        return Array.AsReadOnly(result);
    }

    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_read_graph_xml([In] byte[] xml, uint byteCount, out nint graph, [Out] byte[] error, uint errorSize);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_check(nint graph, [Out] byte[] report, uint reportSize, [Out] byte[] error, uint errorSize);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_counts(nint graph, ref Counts output);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_level_at(nint graph, uint index, ref Level output);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_door_at(nint graph, uint index, ref Door output);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_place_at(nint graph, uint index, ref Place output);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_node_at(nint graph, uint index, ref Node output);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern int wobg_lane_at(nint graph, uint index, ref Lane output);
    [DllImport(Library, CallingConvention = Call, ExactSpelling = true)]
    internal static extern void wobg_free_graph(nint graph);
}
