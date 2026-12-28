using System.Runtime.InteropServices;
using static MacStyle.Native;

namespace MacStyle;

/// <summary>Ses çıkışı seçimi (hoparlör/kulaklık) ve uygulama bazında ses. Sadece Denetim Merkezi'nde açılınca çalışır.</summary>
internal static class AudioMixer
{
    public sealed record Device(string Id, string Name, bool IsDefault);

    /// <summary>Bir uygulamanın ses oturumları (tarayıcı gibi uygulamaların birden çok oturumu olabilir).</summary>
    public sealed class AppVolume
    {
        public required string Name { get; init; }
        public required string? Exe { get; init; }
        internal List<ISimpleAudioVolume> Sessions { get; } = new();

        public double Volume
        {
            get
            {
                try { Sessions[0].GetMasterVolume(out var v); Sessions[0].GetMute(out var m); return m ? 0 : v * 100; }
                catch { return 0; }
            }
            set
            {
                var g = Guid.Empty;
                foreach (var s in Sessions)
                    try { s.SetMasterVolume((float)Math.Clamp(value / 100, 0, 1), ref g); s.SetMute(value < 0.5, ref g); }
                    catch { } // uygulama bu arada kapandı
            }
        }
    }

    public static List<Device> Devices()
    {
        var list = new List<Device>();
        try
        {
            var en = Create<IMMDeviceEnumerator>("BCDE0395-E52F-467C-8E3D-C4579291692E");
            en.GetDefaultAudioEndpoint(0, 1, out var def);
            def.GetId(out var defId);
            en.EnumAudioEndpoints(0 /*eRender*/, 1 /*ACTIVE*/, out var all);
            all.GetCount(out uint n);
            for (uint i = 0; i < n; i++)
            {
                all.Item(i, out var d);
                d.GetId(out var id);
                list.Add(new Device(id, FriendlyName(d) ?? "Ses aygıtı", id == defId));
            }
        }
        catch (COMException) { } // ses aygıtı yok
        catch (Exception ex) { App.Log(ex); }
        return list;
    }

    static string? FriendlyName(IMMDevice d)
    {
        d.OpenPropertyStore(0, out var store);
        var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
        if (store.GetValue(ref key, out var pv) != 0) return null;
        try { return pv.vt == 31 ? Marshal.PtrToStringUni(pv.p) : null; }
        finally { PropVariantClear(ref pv); }
    }

    /// <summary>Varsayılan ses çıkışını değiştirir (Windows'un ses menüsündeki seçimle aynı).</summary>
    public static bool SetDefault(string id)
    {
        try
        {
            var p = Create<IPolicyConfig>("870af99c-171d-4f9e-af0d-e63df40c2bc9");
            bool ok = true;
            for (int role = 0; role < 3; role++) ok &= p.SetDefaultEndpoint(id, role) == 0;
            return ok;
        }
        catch (Exception ex) { App.Log(ex); return false; }
    }

    public static List<AppVolume> Apps()
    {
        var map = new Dictionary<string, AppVolume>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var en = Create<IMMDeviceEnumerator>("BCDE0395-E52F-467C-8E3D-C4579291692E");
            en.GetDefaultAudioEndpoint(0, 1, out var dev);
            var iid = typeof(IAudioSessionManager2).GUID;
            dev.Activate(ref iid, 23, IntPtr.Zero, out var o);
            ((IAudioSessionManager2)o).GetSessionEnumerator(out var sessions);
            sessions.GetCount(out int n);
            for (int i = 0; i < n; i++)
            {
                sessions.GetSession(i, out var s);
                if (s.IsSystemSoundsSession() == 0 || s.GetProcessId(out uint pid) != 0 || pid == 0 || pid == Environment.ProcessId) continue;
                if (s.GetState(out int state) != 0 || state == 2 /*Expired*/) continue;
                var exe = ProcessPath(pid);
                string key = exe ?? "pid:" + pid;
                if (!map.TryGetValue(key, out var a))
                    map[key] = a = new AppVolume { Exe = exe, Name = exe != null ? AppNames.For(exe, exe, IntPtr.Zero) : "Uygulama" };
                a.Sessions.Add((ISimpleAudioVolume)s);
            }
        }
        catch (COMException) { }
        catch (Exception ex) { App.Log(ex); }
        return map.Values.Where(a => a.Sessions.Count > 0).OrderBy(a => a.Name).ToList();
    }

    // ---------------------------------------------------------------- Core Audio arayüzleri
    /// <summary>[ComImport] sınıfı kullanılmaz: Audio.cs aynı CLSID'yi kendi sınıfıyla tanımlar, çalışma zamanı ikisini karıştırıp hata verir.</summary>
    static T Create<T>(string clsid) => (T)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(clsid), true)!)!;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int dataFlow, int mask, out IMMDeviceCollection devices);
        void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        void GetCount(out uint n);
        void Item(uint i, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        void OpenPropertyStore(int access, out IPropertyStore store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    /// <summary>Belgelenmemiş ama Windows Vista'dan beri aynı; ses aygıtı değiştiren bütün araçlar bunu kullanır.</summary>
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        void GetMixFormat(); void GetDeviceFormat(); void ResetDeviceFormat(); void SetDeviceFormat(); void GetProcessingPeriod();
        void SetProcessingPeriod(); void GetShareMode(); void SetShareMode(); void GetPropertyValue(); void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        void GetAudioSessionControl(); void GetSimpleAudioVolume();
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        void GetCount(out int n);
        void GetSession(int i, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        void GetDisplayName(); void SetDisplayName(); void GetIconPath(); void SetIconPath(); void GetGroupingParam(); void SetGroupingParam();
        void RegisterAudioSessionNotification(); void UnregisterAudioSessionNotification(); void GetSessionIdentifier(); void GetSessionInstanceIdentifier();
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession(); // S_OK (0) = sistem sesleri
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, ref Guid ctx);
        void GetMasterVolume(out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
