using System.Runtime.InteropServices;
using System.Text;

namespace WorldOverhaul.BuildingEditor.Graphs;

// Infrastructure's API 3 x64 C ABI. The library is deliberately selected from the chosen game
// installation, never from the application directory or the process DLL search path.
internal static class BuildingGraphNative
{
    const uint ApiVersion = 3;
    internal static string LibraryPath(string gameRoot) =>
        Path.GetFullPath(Path.Combine(gameRoot, "WorldOverhaul", "include", "buildingGraph.dll"));

    // Keep borrowed pointers and delegates scoped to one read. A subsequent read can
    // use a different installation, or a component installed since the previous read.
    internal static T WithLibrary<T>(string gameRoot, Func<Library, T> operation)
    {
        if (string.IsNullOrWhiteSpace(gameRoot))
            throw new IOException("Select a game installation and sync Infrastructure to view building graphs.");
        string path = LibraryPath(gameRoot);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Sync Infrastructure to install buildingGraph.dll in the selected game. Missing file: {path}", path);
        nint handle;
        try { handle = NativeLibrary.Load(path); }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { throw new IOException($"Cannot load Infrastructure x64 graph library at {path}. {ex.Message}", ex); }
        try { return operation(new Library(handle)); }
        catch (EntryPointNotFoundException ex)
        { throw new IOException($"Sync Infrastructure to update {path} to graph API 3. {ex.Message}", ex); }
        finally { NativeLibrary.Free(handle); }
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Header { internal uint ApiVersion, StructureSize; }
    internal static unsafe T Initialize<T>() where T : unmanaged
    {
        T value = default;
        *(Header*)&value = new Header { ApiVersion = ApiVersion, StructureSize = (uint)sizeof(T) };
        return value;
    }
    static void CheckHeader(Header h, int expectedSize)
    {
        if (h.ApiVersion != ApiVersion || h.StructureSize < expectedSize)
            throw new IOException($"The selected buildingGraph.dll returned API {h.ApiVersion}, structure size {h.StructureSize}; expected API 3 and at least {expectedSize} bytes.");
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Counts
    {
        internal Header Header;
        internal nint Building, Source, Generator;
        internal uint Levels, Groups, Doors, Bays, Nodes, Lanes;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Level
    {
        internal Header Header;
        internal nint Id;
        internal double Height, Clearance;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Group
    {
        internal Header Header;
        internal nint Id;
        internal uint Moving, LeavingFirst;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Door
    {
        internal Header Header;
        internal nint Id;
        internal int Connection;
        internal uint Reserved;
        internal GraphPoint Position;
        internal double DirX, DirZ;
        internal uint Right, Left;
        internal double LaneOffset, Funnel, FunnelPerMetre, FunnelMax;
        internal nint Level, Group, Source;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Bay
    {
        internal Header Header;
        internal nint Id;
        internal uint Kind, Flip;
        internal GraphPoint Position;
        internal double Angle, Length;
        internal GraphPoint Entry, Exit;
        internal uint Electric, Reserved;
        internal nint Group, Source, Follows;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Move { internal nint From, To; internal uint FromLane, ToLane; }
    [StructLayout(LayoutKind.Sequential)] internal struct Node
    {
        internal Header Header;
        internal nint Id;
        internal GraphPoint Position;
        internal nint Level;
        internal uint Role, MoveCount;
        internal nint DoorLane, Moves, Source;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Piece
    {
        internal uint Kind, Written;
        internal GraphPoint Start, End;
        internal double CenterX, CenterZ, Radius, Angle, Heading, Length;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Lane
    {
        internal Header Header;
        internal nint Id, From, To;
        internal uint FromNode, ToNode;
        internal nint Pieces;
        internal uint PieceCount, Electric;
        internal double Speed;
        internal nint Follows, Group, Source;
        internal double Length, Width;
        internal int Direction;
        internal uint Reserved;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct LanePosition
    {
        internal Header Header;
        internal GraphPoint Position;
        internal double DirX, DirZ, Curvature;
        internal uint Piece, Reserved;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int ReadRow(nint graph, uint index, nint destination);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int ReadXml(byte[] bytes, uint count, out nint graph, byte[] error, uint errorSize);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int ReadDefinitionText(byte[] text, uint count, [MarshalAs(UnmanagedType.LPUTF8Str)] string building, uint flags, out nint graph, byte[] notes, uint notesSize, byte[] error, uint errorSize);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int CheckGraph(nint graph, byte[] report, uint reportSize, byte[] error, uint errorSize);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int CountsCall(nint graph, ref Counts output);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int LanePositionCall(nint graph, uint lane, double distance, ref LanePosition output);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void FreeGraph(nint graph);

    internal delegate int ReadRow<TRow>(nint graph, uint index, ref TRow output) where TRow : unmanaged;

    internal sealed class Library
    {
        internal readonly ReadXml ReadGraph;
        internal readonly ReadDefinitionText ReadDefinition;
        internal readonly CheckGraph Check;
        internal readonly FreeGraph Free;
        internal readonly ReadRow<Level> LevelAt;
        internal readonly ReadRow<Group> GroupAt;
        internal readonly ReadRow<Door> DoorAt;
        internal readonly ReadRow<Bay> BayAt;
        internal readonly ReadRow<Node> NodeAt;
        internal readonly ReadRow<Lane> LaneAt;
        readonly CountsCall counts;
        readonly LanePositionCall position;

        internal Library(nint handle)
        {
            // Resolve every required export before making any calls. Older editor DLLs
            // lack the definition-text, group, bay and lane-position entry points.
            T Export<T>(string name) where T : Delegate =>
                Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(handle, name));
            ReadGraph = Export<ReadXml>("wobg_read_graph_xml");
            ReadDefinition = Export<ReadDefinitionText>("wobg_read_definition_text");
            Check = Export<CheckGraph>("wobg_check");
            Free = Export<FreeGraph>("wobg_free_graph");
            counts = Export<CountsCall>("wobg_counts");
            position = Export<LanePositionCall>("wobg_lane_position");
            LevelAt = BindRow<Level>(Export<ReadRow>("wobg_level_at"));
            GroupAt = BindRow<Group>(Export<ReadRow>("wobg_group_at"));
            DoorAt = BindRow<Door>(Export<ReadRow>("wobg_door_at"));
            BayAt = BindRow<Bay>(Export<ReadRow>("wobg_bay_at"));
            NodeAt = BindRow<Node>(Export<ReadRow>("wobg_node_at"));
            LaneAt = BindRow<Lane>(Export<ReadRow>("wobg_lane_at"));
        }

        static unsafe ReadRow<T> BindRow<T>(ReadRow read) where T : unmanaged =>
            (nint graph, uint index, ref T row) =>
            {
                fixed (T* destination = &row)
                {
                    int status = read(graph, index, (nint)destination);
                    if (status == 0) CheckHeader(*(Header*)destination, sizeof(T));
                    return status;
                }
            };

        internal Counts GetCounts(nint graph)
        {
            var result = Initialize<Counts>();
            Require(counts(graph, ref result));
            CheckHeader(result.Header, Marshal.SizeOf<Counts>());
            return result;
        }

        internal GraphPoint Position(nint graph, uint lane, double distance)
        {
            var result = Initialize<LanePosition>();
            Require(position(graph, lane, distance, ref result));
            CheckHeader(result.Header, Marshal.SizeOf<LanePosition>());
            return result.Position;
        }
    }

    internal static string Text(nint pointer) => Marshal.PtrToStringUTF8(pointer) ?? "";
    internal static string Message(byte[] buffer, int status)
    {
        int length = Array.IndexOf(buffer, (byte)0);
        return length > 0 ? Encoding.UTF8.GetString(buffer, 0, length) : $"Building graph library returned status {status}.";
    }
    internal static void Require(int status)
    { if (status != 0) throw new InvalidDataException($"Invalid building graph record (status {status})."); }
    internal static IReadOnlyList<TResult> Rows<TRow, TResult>(nint graph, uint count, ReadRow<TRow> readRow, Func<TRow, TResult> convert) where TRow : unmanaged
    {
        var result = new TResult[checked((int)count)];
        for (uint i = 0; i < count; ++i) { var row = Initialize<TRow>(); Require(readRow(graph, i, ref row)); result[i] = convert(row); }
        return Array.AsReadOnly(result);
    }
}
