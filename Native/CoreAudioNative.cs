using System.Runtime.InteropServices;

namespace VirtuaSwitcher.Native;

/// <summary>
/// Minimal Windows Core Audio interop: list playback endpoints and set the default one.
/// Deliberately has no timers, session tracking or notification callbacks, so nothing
/// keeps running after a call returns.
/// </summary>
internal static class CoreAudioNative
{
    public const int eRender = 0;
    public const int eMultimedia = 1;
    public const uint DEVICE_STATE_ACTIVE = 0x1;
    public const uint STGM_READ = 0;
    public const ushort VT_LPWSTR = 31;

    // PKEY_Device_FriendlyName
    public static PROPERTYKEY PKEY_Device_FriendlyName = new()
    {
        fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        pid = 14
    };

    [StructLayout(LayoutKind.Sequential)]
    public struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    // Laid out to match PROPVARIANT on both x86 (16 bytes) and x64 (24 bytes).
    [StructLayout(LayoutKind.Sequential)]
    public struct PROPVARIANT
    {
        public ushort vt;
        public ushort reserved1;
        public ushort reserved2;
        public ushort reserved3;
        public IntPtr value;
        public IntPtr value2;
    }

    [DllImport("ole32.dll")]
    public static extern int PropVariantClear(ref PROPVARIANT pvar);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    public class MMDeviceEnumerator;

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    public class PolicyConfigClient;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, uint stateMask, out IMMDeviceCollection devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceCollection
    {
        [PreserveSig]
        int GetCount(out uint count);

        [PreserveSig]
        int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, out IntPtr instance);

        [PreserveSig]
        int OpenPropertyStore(uint access, out IPropertyStore properties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint count);

        [PreserveSig]
        int GetAt(uint index, out PROPERTYKEY key);

        [PreserveSig]
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
    }

    // Undocumented but long-stable interface; it is the only way to change the default endpoint.
    // The slots before SetDefaultEndpoint are never called and only keep the vtable aligned.
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPolicyConfig
    {
        [PreserveSig] int Slot0_GetMixFormat();
        [PreserveSig] int Slot1_GetDeviceFormat();
        [PreserveSig] int Slot2_ResetDeviceFormat();
        [PreserveSig] int Slot3_SetDeviceFormat();
        [PreserveSig] int Slot4_GetProcessingPeriod();
        [PreserveSig] int Slot5_SetProcessingPeriod();
        [PreserveSig] int Slot6_GetShareMode();
        [PreserveSig] int Slot7_SetShareMode();
        [PreserveSig] int Slot8_GetPropertyValue();
        [PreserveSig] int Slot9_SetPropertyValue();

        [PreserveSig]
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
    }
}
