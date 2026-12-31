using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BloxCode.Core;

/// <summary>A microphone or the speakers, as Windows has them now.</summary>
/// <param name="Volume">0–1.</param>
public sealed record AudioDevice(string Name, float Volume, bool Muted);

/// <summary>One program's slider in the volume mixer: each device it plays on has its own.</summary>
public readonly record struct SoundSlider(int Program, string Device);

/// <summary>
/// Windows' sound: the default devices, how loud the microphone hears, and Roblox's own slider in the
/// volume mixer. All of it through the mixer's documented interfaces; nothing in Roblox is touched.
/// </summary>
public static class Audio
{
    private const int Render = 0, Capture = 1, Console = 0, All = 0x17;

    /// <summary>The device programs use unless told otherwise; null when there is none.</summary>
    public static AudioDevice? Default(bool microphone)
    {
        IMMDevice? device = null;
        try
        {
            if ((device = Endpoint(microphone)) is null)
                return null;
            var volume = (IAudioEndpointVolume)Activate(device, typeof(IAudioEndpointVolume).GUID);
            try
            {
                Marshal.ThrowExceptionForHR(volume.GetMasterVolumeLevelScalar(out float level));
                Marshal.ThrowExceptionForHR(volume.GetMute(out bool muted));
                return new(NameOf(device), level, muted);
            }
            finally { Marshal.ReleaseComObject(volume); }
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidCastException)
        {
            Logger.Warn("Audio::Default", ex.Message);
            return null;
        }
        finally { Release(device); }
    }

    private static IMMDevice? Endpoint(bool microphone)
    {
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try { return devices.GetDefaultAudioEndpoint(microphone ? Capture : Render, Console, out var device) == 0 ? device : null; }
        finally { Marshal.ReleaseComObject(devices); }
    }

    private static object Activate(IMMDevice device, Guid type)
    {
        Marshal.ThrowExceptionForHR(device.Activate(ref type, All, IntPtr.Zero, out object made));
        return made;
    }

    private static string NameOf(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) != 0)
            return "?";
        try
        {
            var key = new PropertyKey { Format = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };   // PKEY_Device_FriendlyName
            if (store.GetValue(ref key, out var value) != 0)
                return "?";
            string? name = value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null;
            PropVariantClear(ref value);
            return name ?? "?";
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    private static void Release(object? com)
    {
        if (com is not null)
            Marshal.ReleaseComObject(com);
    }

    /// <summary>
    /// How loud the default microphone hears. Windows only measures one that is in use, so it is
    /// opened; what it picks up is never read, only the level Windows gives.
    /// </summary>
    public sealed class MicrophoneLevel : IDisposable
    {
        private IAudioClient? _client;
        private IAudioMeterInformation? _meter;

        /// <exception cref="UnauthorizedAccessException">Windows' privacy settings keep programs from the microphone.</exception>
        /// <exception cref="COMException">There is no microphone, or it is held by a program that shares it with no one.</exception>
        public MicrophoneLevel()
        {
            var device = Endpoint(microphone: true) ?? throw new COMException("no microphone");
            try
            {
                _client = (IAudioClient)Activate(device, typeof(IAudioClient).GUID);
                Marshal.ThrowExceptionForHR(_client.GetMixFormat(out IntPtr format));
                try { Marshal.ThrowExceptionForHR(_client.Initialize(0, 0, 2_000_000, 0, format, IntPtr.Zero)); }
                finally { Marshal.FreeCoTaskMem(format); }
                _meter = (IAudioMeterInformation)Activate(device, typeof(IAudioMeterInformation).GUID);
                Marshal.ThrowExceptionForHR(_client.Start());
            }
            catch
            {
                Dispose();
                throw;
            }
            finally { Release(device); }
        }

        /// <summary>The loudest since the last time it was asked, 0–1.</summary>
        public float Peak => _meter is not null && _meter.GetPeakValue(out float peak) == 0 ? peak : 0;

        public void Dispose()
        {
            _client?.Stop();
            Release(_meter);
            Release(_client);
            (_client, _meter) = (null, null);
        }
    }

    /// <summary>
    /// Does something to each of these programs' sliders in the volume mixer; says how many there were.
    /// A program has none until it first plays a sound, and one on each device it plays on.
    /// </summary>
    private static int ForSessions(ICollection<int> pids, Action<ISimpleAudioVolume, SoundSlider> act)
    {
        int found = 0;
        if (pids.Count > 0)
            foreach (var (device, id) in Outputs())
                try { found += ForSessions(device, id, pids, act); }
                finally { Release(device); }
        return found;
    }

    /// <summary>Every output in use, the default one first: headphones plugged in during a game leave the old slider where it was.</summary>
    private static List<(IMMDevice Device, string Id)> Outputs()
    {
        var found = new List<(IMMDevice, string)>();
        void Add(IMMDevice device)
        {
            string id = "";
            if (device.GetId(out IntPtr text) == 0)
            {
                id = Marshal.PtrToStringUni(text) ?? "";
                Marshal.FreeCoTaskMem(text);
            }
            if (found.Any(f => f.Item2 == id))
                Release(device);
            else
                found.Add((device, id));
        }

        IMMDeviceEnumerator? devices = null;
        IMMDeviceCollection? all = null;
        try
        {
            devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (devices.GetDefaultAudioEndpoint(Render, Console, out var first) == 0)
                Add(first);
            const int active = 1;
            if (devices.EnumAudioEndpoints(Render, active, out all) == 0 && all.GetCount(out int count) == 0)
                for (int i = 0; i < count; i++)
                    if (all.Item(i, out var device) == 0)
                        Add(device);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException) { Logger.Warn("Audio::Outputs", ex.Message); }
        finally
        {
            Release(all);
            Release(devices);
        }
        return found;
    }

    private static int ForSessions(IMMDevice device, string id, ICollection<int> pids, Action<ISimpleAudioVolume, SoundSlider> act)
    {
        IAudioSessionManager2? manager = null;
        IAudioSessionEnumerator? sessions = null;
        int found = 0;
        try
        {
            manager = (IAudioSessionManager2)Activate(device, typeof(IAudioSessionManager2).GUID);
            Marshal.ThrowExceptionForHR(manager.GetSessionEnumerator(out sessions));
            Marshal.ThrowExceptionForHR(sessions.GetCount(out int count));
            for (int i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != 0)
                    continue;
                try
                {
                    if (session is IAudioSessionControl2 control && control.GetProcessId(out int pid) >= 0 && pids.Contains(pid) && session is ISimpleAudioVolume volume)
                    {
                        act(volume, new(pid, id));
                        found++;
                    }
                }
                finally { Marshal.ReleaseComObject(session); }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException) { Logger.Warn("Audio::Sessions", ex.Message); }
        finally
        {
            Release(sessions);
            Release(manager);
        }
        return found;
    }

    /// <summary>Sets their volume, 0–1. False when none of them has a slider yet.</summary>
    /// <param name="done">The sliders to leave alone; the ones changed now are added.</param>
    public static bool SetVolume(ICollection<int> pids, float volume, HashSet<SoundSlider>? done = null)
    {
        var context = Guid.Empty;
        return ForNew(pids, done, s => s.SetMasterVolume(Math.Clamp(volume, 0, 1), ref context));
    }

    /// <inheritdoc cref="SetVolume"/>
    public static bool SetMuted(ICollection<int> pids, bool muted, HashSet<SoundSlider>? done = null)
    {
        var context = Guid.Empty;
        return ForNew(pids, done, s => s.SetMute(muted, ref context));
    }

    private static bool ForNew(ICollection<int> pids, HashSet<SoundSlider>? done, Action<ISimpleAudioVolume> act)
    {
        var changed = new List<SoundSlider>();   // Added at the end: a program can have several on one device.
        int found = ForSessions(pids, (s, slider) =>
        {
            if (done?.Contains(slider) == true)
                return;
            act(s);
            changed.Add(slider);
        });
        done?.UnionWith(changed);
        return found > 0;
    }

    /// <summary>The first one's volume and whether it is muted; null without a slider.</summary>
    public static (float Volume, bool Muted)? Volume(ICollection<int> pids)
    {
        (float, bool)? result = null;
        ForSessions(pids, (s, _) =>
        {
            if (result is null && s.GetMasterVolume(out float volume) == 0 && s.GetMute(out bool muted) == 0)
                result = (volume, muted);
        });
        return result;
    }

    /// <summary>The devices the last Roblox used, from its log: "[FLog::Audio] InputDevice 0: Microphone (…)([id])". Null when it doesn't say.</summary>
    public static (string? Microphone, string? Speakers) RobloxDevices(IEnumerable<string> log)
    {
        string? microphone = null, speakers = null;
        foreach (string line in log)
        {
            if (Named(line, "[FLog::Audio] InputDevice 0: ") is { } input)
                microphone = input;
            else if (Named(line, "[FLog::Audio] OutputDevice 0: ") is { } output)
                speakers = output;
        }
        return (microphone, speakers);

        static string? Named(string line, string mark)
        {
            int at = line.IndexOf(mark, StringComparison.Ordinal);
            // Only where the log itself writes it, not inside something a game printed.
            if (at < 0 || line.IndexOf('[') != at)
                return null;
            string name = line[(at + mark.Length)..];
            int end = name.IndexOf("([", StringComparison.Ordinal) is >= 0 and var id ? id : name.IndexOf(" [", StringComparison.Ordinal) is >= 0 and var bus ? bus : name.Length;
            return name[..end].Trim() is { Length: > 0 } found ? found : null;
        }
    }

    /// <summary>A short tone on the left and then on the right, as a WAV file.</summary>
    public static byte[] LeftRightTone()
    {
        const int rate = 44100, half = rate * 7 / 10;
        using var stream = new MemoryStream();
        using var wav = new BinaryWriter(stream);
        int bytes = half * 2 * 4;
        wav.Write("RIFF"u8); wav.Write(36 + bytes); wav.Write("WAVEfmt "u8); wav.Write(16);
        wav.Write((short)1); wav.Write((short)2); wav.Write(rate); wav.Write(rate * 4); wav.Write((short)4); wav.Write((short)16);
        wav.Write("data"u8); wav.Write(bytes);
        for (int side = 0; side < 2; side++)
            for (int i = 0; i < half; i++)
            {
                // Fades in and out, or it would click.
                double fade = Math.Min(1, Math.Min(i, half - i) / (rate * 0.05));
                short sample = (short)(Math.Sin(2 * Math.PI * (side == 0 ? 523.25 : 659.25) * i / rate) * fade * 6000);
                wav.Write(side == 0 ? sample : (short)0);
                wav.Write(side == 0 ? (short)0 : sample);
            }
        wav.Flush();
        return stream.ToArray();
    }

    // ===== Core Audio =====

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid type, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object made);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId(out IntPtr id);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public int Id; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant { [FieldOffset(0)] public short Type; [FieldOffset(8)] public IntPtr Pointer; }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out int count);
        [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(int channel, float level, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(int channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int share, int flags, long buffer, long period, IntPtr format, IntPtr session);
        [PreserveSig] int GetBufferSize(out int frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out int frames);
        [PreserveSig] int IsFormatSupported(int share, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long least);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
    private interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr session, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr session, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d")]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(IntPtr group, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr notify);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr notify);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out int pid);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float volume, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float volume);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}
