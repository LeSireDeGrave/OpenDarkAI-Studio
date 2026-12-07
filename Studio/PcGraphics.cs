using System.Runtime.InteropServices;

namespace Studio;

internal sealed record PcAdapter(string Name, ulong Dedicated, ulong Shared)
{
    internal static PcAdapter[] Read()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var factoryId = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        try
        {
            if (CreateDXGIFactory1(in factoryId, out var factory) < 0 || factory == IntPtr.Zero) return [];
            try
            {
                var enumerate = Method<EnumAdapters1>(factory, 12);
                var adapters = new List<PcAdapter>();
                for (uint index = 0; index < 32; index++)
                {
                    if (enumerate(factory, index, out var adapter) < 0 || adapter == IntPtr.Zero) break;
                    try
                    {
                        if (Method<GetDesc1>(adapter, 10)(adapter, out var desc) >= 0 &&
                            (desc.Flags & 2) == 0 && !string.IsNullOrWhiteSpace(desc.Name))
                            adapters.Add(new(desc.Name, desc.DedicatedVideo.ToUInt64(), desc.SharedSystem.ToUInt64()));
                    }
                    finally { Marshal.Release(adapter); }
                }
                return [.. adapters];
            }
            finally { Marshal.Release(factory); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return []; }
    }

    private static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(in Guid iid, out IntPtr factory);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1(IntPtr factory, uint index, out IntPtr adapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDesc1(IntPtr adapter, out AdapterDesc1 description);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Name;
        public uint VendorId, DeviceId, SubSystemId, Revision;
        public UIntPtr DedicatedVideo, DedicatedSystem, SharedSystem;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }
}
