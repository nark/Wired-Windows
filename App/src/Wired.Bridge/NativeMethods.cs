// The functions of wired_bridge.h, one for one. A test compares this file with the header: names,
// order and kinds of the parameters, fields of the structure, numbers of the results.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Wired.Bridge;

/// <summary>What the functions of the bridge return.</summary>
public enum BridgeStatus
{
    Ok = 0,
    InvalidHandle = 1,
    InvalidArgument = 2,
    InvalidJson = 3,
    UnknownCommand = 4,
    InCallback = 5,
    IncompatibleVersion = 6,
    NoSpecification = 7,
    Busy = 8,
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct EngineOptions
{
    public uint size;
    public uint version_major;
    public byte* data_folder;
    public byte* specification;
    public byte* application_name;
    public byte* application_version;
    public byte* application_build;
    public byte* storage_key;
    public nuint storage_key_length;
}

internal static unsafe partial class NativeMethods
{
    public const string Library = "WiredBridge";
    public const uint VersionMajor = 2;
    public const uint VersionMinor = 14;

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static partial uint wired_bridge_version();

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static partial int wired_engine_open(EngineOptions* options, delegate* unmanaged[Cdecl]<void*, ulong, byte*, byte*, nuint, void> callback, void* context, ulong* engine);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static partial int wired_engine_close(ulong engine);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static partial int wired_session_open(ulong engine, byte* configuration, nuint configuration_length, byte* password, nuint password_length, ulong* session);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static partial int wired_session_close(ulong session);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static partial int wired_session_send(ulong session, byte* command, byte* json, nuint json_length, ulong* request);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static partial int wired_ask(byte* question, byte* json, nuint json_length, delegate* unmanaged[Cdecl]<void*, byte*, nuint, void> answer, void* context);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    public static partial void wired_bridge_counts(uint* engines, uint* sessions, uint* connections);
}
