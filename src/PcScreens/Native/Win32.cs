using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PcScreens.Native;

internal static class Win32
{
    internal const uint GenericRead = 0x80000000;
    internal const uint GenericWrite = 0x40000000;
    internal const uint FileShareRead = 0x1;
    internal const uint FileShareWrite = 0x2;
    internal const uint OpenExisting = 3;
    internal const uint FileAttributeNormal = 0x80;
    internal const uint FileFlagOverlapped = 0x40000000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern SafeFileHandle CreateFile(
        string fileName, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
    private static extern int CM_Get_Device_Interface_List_Size(out int length, ref Guid classGuid, string? deviceId, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_ListW")]
    private static extern int CM_Get_Device_Interface_List(ref Guid classGuid, string? deviceId, char[] buffer, int length, int flags);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out nint preparsed);

    [DllImport("hid.dll")]
    private static extern bool HidD_FreePreparsedData(nint preparsed);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(nint preparsed, out HidpCaps caps);

    [StructLayout(LayoutKind.Sequential)]
    internal struct HidpCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    internal static IReadOnlyList<string> DeviceInterfaces(Guid classGuid)
    {
        const int presentOnly = 0;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var rc = CM_Get_Device_Interface_List_Size(out var length, ref classGuid, null, presentOnly);
            if (rc != 0) throw new Win32Exception($"CM_Get_Device_Interface_List_Size falhou: {rc}");
            var buffer = new char[length];
            rc = CM_Get_Device_Interface_List(ref classGuid, null, buffer, length, presentOnly);
            const int bufferSmall = 0x1A;
            if (rc == bufferSmall) continue;
            if (rc != 0) throw new Win32Exception($"CM_Get_Device_Interface_List falhou: {rc}");
            return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        throw new Win32Exception("A lista de interfaces mudou durante a leitura.");
    }

    internal static HidpCaps HidCaps(SafeFileHandle device)
    {
        if (!HidD_GetPreparsedData(device, out var preparsed))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            const int hidpStatusSuccess = 0x00110000;
            var status = HidP_GetCaps(preparsed, out var caps);
            if (status != hidpStatusSuccess) throw new Win32Exception($"HidP_GetCaps falhou: 0x{status:X8}");
            return caps;
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }
}
