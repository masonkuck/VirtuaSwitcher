using AudioSwitcher.AudioApi;
using AudioSwitcher.AudioApi.CoreAudio;

namespace VirtuaSwitcher.Services;

public class AudioService
{
    // NOTE: We deliberately do NOT hold a long-lived CoreAudioController.
    //
    // A persistent controller subscribes to system audio-endpoint notifications and
    // tracks every application's audio session in the background. AudioSwitcher 3.0.3
    // leaks references through that session/notification machinery, so a controller
    // kept alive for the whole process slowly accumulates memory (tens of GB over days
    // of normal desktop session churn).
    //
    // Instead we construct one per operation inside a `using` so it lives for only a
    // few milliseconds. These operations are rare (opening Settings, applying a preset)
    // and latency-tolerant, so the per-call enumeration cost is acceptable.

    public List<(string Id, string Name)> GetPlaybackDevices()
    {
        try
        {
            using var controller = new CoreAudioController();
            return controller
                .GetPlaybackDevices(DeviceState.Active)
                .OrderBy(d => d.FullName)
                .Select(d => (d.Id.ToString(), d.FullName))
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public string? GetDefaultPlaybackDeviceId()
    {
        try
        {
            using var controller = new CoreAudioController();
            return controller.DefaultPlaybackDevice?.Id.ToString();
        }
        catch
        {
            return null;
        }
    }

    public string? SetDefaultPlaybackDevice(string deviceId)
    {
        try
        {
            using var controller = new CoreAudioController();
            var device = controller.GetPlaybackDevices(DeviceState.Active)
                .FirstOrDefault(d => d.Id.ToString() == deviceId);

            if (device is null)
                return $"Audio device not found.";

            device.SetAsDefault();
            return null;
        }
        catch (Exception ex)
        {
            return $"Failed to set audio device: {ex.Message}";
        }
    }
}
