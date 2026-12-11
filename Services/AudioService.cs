using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using static VirtuaSwitcher.Native.CoreAudioNative;

namespace VirtuaSwitcher.Services;

public partial class AudioService
{
    // Calls Windows Core Audio directly, and releases every COM object before returning.
    //
    // This replaces AudioSwitcher 3.0.3, whose CoreAudioController.Dispose never disposes its
    // devices: each one stayed subscribed to a static 100 ms timer forever, so every controller
    // created permanently added background work, exceptions and handles.

    // Saved presets store the endpoint GUID, e.g. "{0.0.0.00000000}.{<guid>}" -> "<guid>".
    [GeneratedRegex("[a-fA-F0-9]{8}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{4}-[a-fA-F0-9]{12}")]
    private static partial Regex GuidPattern();

    private readonly record struct Endpoint(string RealId, string Id, string Name);

    public List<(string Id, string Name)> GetPlaybackDevices()
    {
        try
        {
            return EnumerateActivePlaybackEndpoints()
                .OrderBy(d => d.Name)
                .Select(d => (d.Id, d.Name))
                .ToList();
        }
        catch (Exception ex)
        {
            Diagnostics.Event($"Audio: listing devices failed: {ex.Message}");
            return [];
        }
    }

    public string? GetDefaultPlaybackDeviceId()
    {
        object? enumeratorObject = null;
        IMMDevice? device = null;
        try
        {
            enumeratorObject = new MMDeviceEnumerator();
            var enumerator = (IMMDeviceEnumerator)enumeratorObject;
            Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out device));
            Marshal.ThrowExceptionForHR(device.GetId(out var realId));
            return ToPresetId(realId);
        }
        catch (Exception ex)
        {
            Diagnostics.Event($"Audio: reading default device failed: {ex.Message}");
            return null;
        }
        finally
        {
            Release(device);
            Release(enumeratorObject);
        }
    }

    public string? SetDefaultPlaybackDevice(string deviceId)
    {
        object? policyObject = null;
        try
        {
            var endpoint = EnumerateActivePlaybackEndpoints()
                .FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));

            if (endpoint.RealId is null)
                return "Audio device not found.";

            policyObject = new PolicyConfigClient();
            int hr = ((IPolicyConfig)policyObject).SetDefaultEndpoint(endpoint.RealId, eMultimedia);
            return hr >= 0 ? null : $"Failed to set audio device (0x{hr:X8}).";
        }
        catch (Exception ex)
        {
            return $"Failed to set audio device: {ex.Message}";
        }
        finally
        {
            Release(policyObject);
        }
    }

    private static List<Endpoint> EnumerateActivePlaybackEndpoints()
    {
        object? enumeratorObject = null;
        IMMDeviceCollection? collection = null;
        try
        {
            enumeratorObject = new MMDeviceEnumerator();
            var enumerator = (IMMDeviceEnumerator)enumeratorObject;
            Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, out collection));
            Marshal.ThrowExceptionForHR(collection.GetCount(out uint count));

            var endpoints = new List<Endpoint>((int)count);
            for (uint i = 0; i < count; i++)
            {
                IMMDevice? device = null;
                try
                {
                    Marshal.ThrowExceptionForHR(collection.Item(i, out device));
                    Marshal.ThrowExceptionForHR(device.GetId(out var realId));

                    // One endpoint with an unreadable property store must not hide all the others.
                    string name;
                    try { name = ReadFriendlyName(device); }
                    catch { name = "Unknown audio device"; }

                    endpoints.Add(new Endpoint(realId, ToPresetId(realId), name));
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException)
                {
                    // Skip a device that vanished or failed mid-enumeration.
                }
                finally
                {
                    Release(device);
                }
            }
            return endpoints;
        }
        finally
        {
            Release(collection);
            Release(enumeratorObject);
        }
    }

    private static string ReadFriendlyName(IMMDevice device)
    {
        IPropertyStore? store = null;
        var value = default(PROPVARIANT);
        try
        {
            Marshal.ThrowExceptionForHR(device.OpenPropertyStore(STGM_READ, out store));
            var key = PKEY_Device_FriendlyName;
            Marshal.ThrowExceptionForHR(store.GetValue(ref key, out value));
            return value.vt == VT_LPWSTR
                ? Marshal.PtrToStringUni(value.value) ?? "Unknown"
                : "Unknown";
        }
        finally
        {
            PropVariantClear(ref value);
            Release(store);
        }
    }

    private static string ToPresetId(string realId)
    {
        var match = GuidPattern().Match(realId);
        return match.Success ? new Guid(match.Value).ToString() : realId;
    }

    private static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
            Marshal.ReleaseComObject(comObject);
    }
}
