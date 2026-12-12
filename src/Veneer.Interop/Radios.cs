using Veneer.Core;
using Windows.Devices.Radios;
using WinRadioKind = Windows.Devices.Radios.RadioKind;

namespace Veneer.Interop;

public enum RadioKind
{
    WiFi,
    Bluetooth,
}

/// <summary>Wi-Fi and Bluetooth on/off. A user's click, like Quick Settings: no snapshot, no restore.</summary>
public interface IRadios
{
    /// <summary>On or off; null when the PC has no such radio or Windows denies access.</summary>
    Task<bool?> GetAsync(RadioKind kind);

    Task<bool> SetAsync(RadioKind kind, bool on);

    /// <summary>Raised on a thread-pool thread when a radio changes, from Veneer or from elsewhere.</summary>
    event Action? Changed;
}

/// <summary>Windows.Devices.Radios. Call from a background thread: the first call asks Windows for access.</summary>
public sealed class Radios : IRadios
{
    readonly SemaphoreSlim gate = new(1, 1);
    IReadOnlyList<Radio>? radios;
    bool denied;

    public event Action? Changed;

    public async Task<bool?> GetAsync(RadioKind kind) => await Find(kind).ConfigureAwait(false) is { } radio ? radio.State == RadioState.On : null;

    public async Task<bool> SetAsync(RadioKind kind, bool on)
    {
        if (await Find(kind).ConfigureAwait(false) is not { } radio)
            return false;
        try
        {
            var result = await radio.SetStateAsync(on ? RadioState.On : RadioState.Off);
            Log.Write($"radios: {kind} {(on ? "on" : "off")}: {result}");
            return result == RadioAccessStatus.Allowed;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Write($"radios: {kind} {(on ? "on" : "off")} failed: {e.Message}");
            return false;
        }
    }

    async Task<Radio?> Find(RadioKind kind)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (radios is null && !denied)
            {
                var access = await Radio.RequestAccessAsync();
                Log.Write($"radios: access {access}");
                if (access != RadioAccessStatus.Allowed)
                {
                    denied = true;
                    return null;
                }

                radios = await Radio.GetRadiosAsync();
                foreach (var r in radios)
                    r.StateChanged += (_, _) => Changed?.Invoke();
            }

            var wanted = kind == RadioKind.WiFi ? WinRadioKind.WiFi : WinRadioKind.Bluetooth;
            return radios?.FirstOrDefault(r => r.Kind == wanted);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Write($"radios: unavailable: {e.Message}");
            denied = true;
            return null;
        }
        finally
        {
            gate.Release();
        }
    }
}
