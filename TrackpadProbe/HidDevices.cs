using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace TrackpadProbe;

internal sealed record HidCollection(string Path, ushort VendorId, ushort ProductId, Native.HidCaps Caps, string Drivers)
{
    public bool IsApple => VendorId is 0x05AC or 0x004C;
    public bool IsFirstGenTrackpad => IsApple && ProductId == 0x030E;
}

internal static class HidDevices
{
    public static List<HidCollection> List(Action<string> log)
    {
        Native.HidD_GetHidGuid(out var guid);
        var found = new List<HidCollection>();
        if (Native.CM_Get_Device_Interface_List_SizeW(out uint length, ref guid, null, 0) != 0) return found;
        var buffer = new char[length];
        if (Native.CM_Get_Device_Interface_ListW(ref guid, null, buffer, length, 0) != 0) return found;

        foreach (var path in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            using var handle = Open(path, 0);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                if (path.Contains("05ac", StringComparison.OrdinalIgnoreCase)) log($"  無法開啟，錯誤 {error}：{path}");
                continue;
            }
            var attributes = new Native.HidAttributes { Size = Marshal.SizeOf<Native.HidAttributes>() };
            if (!Native.HidD_GetAttributes(handle, ref attributes)) continue;
            var caps = new Native.HidCaps();
            if (Native.HidD_GetPreparsedData(handle, out var data))
            {
                Native.HidP_GetCaps(data, out caps);
                Native.HidD_FreePreparsedData(data);
            }
            found.Add(new HidCollection(path, attributes.VendorId, attributes.ProductId, caps, DescribeDrivers(path)));
        }
        return found;
    }

    public static SafeFileHandle Open(string path, uint access, uint flags = 0) =>
        Native.CreateFileW(path, access, Native.ShareReadWrite, IntPtr.Zero, Native.OpenExisting, flags, IntPtr.Zero);

    /// <summary>Service and filter names for the collection and the two devices above it (read only).</summary>
    private static string DescribeDrivers(string path)
    {
        // \\?\HID#hardware#instance#{guid} -> HID\hardware\instance
        var parts = path[4..].Split('#');
        if (parts.Length < 3) return "?";
        if (Native.CM_Locate_DevNodeW(out uint node, string.Join('\\', parts[..3]), 0) != 0) return "?";

        var levels = new List<string>();
        for (int level = 0; level < 3; level++)
        {
            // 5 = service, 0x12 = upper filters, 0x13 = lower filters
            levels.Add($"{Property(node, 5)} (upper: {Property(node, 0x12)}; lower: {Property(node, 0x13)})");
            if (Native.CM_Get_Parent(out node, node, 0) != 0) break;
        }
        return string.Join(" <- ", levels);
    }

    private static string Property(uint node, uint property)
    {
        var buffer = new byte[1024];
        uint length = (uint)buffer.Length;
        if (Native.CM_Get_DevNode_Registry_PropertyW(node, property, out _, buffer, ref length, 0) != 0) return "-";
        return Encoding.Unicode.GetString(buffer, 0, (int)length).TrimEnd('\0').Replace('\0', ',');
    }
}
