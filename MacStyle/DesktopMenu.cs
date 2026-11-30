using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MacStyle;

/// <summary>
/// Masaüstünün boş yerine sağ tıklayınca çıkan Windows menüsü yerine MacStyle'ın Liquid Glass menüsü.
/// İçerik Windows'un kendisinden alınır (masaüstü görünümünün arka plan menüsü: Görünüm, Sırala, Yenile, Yeni,
/// Görüntü ayarları, Kişiselleştir, sürücülerin eklediği öğeler...) ve seçilen komutu yine Windows çalıştırır.
/// Fare izlenmez: sadece "menü açıldı" olayı dinlenir (boştayken maliyeti yok). Simgeye sağ tıklama Windows'ta kalır.
/// </summary>
internal static class DesktopMenu
{
    // ---------------------------------------------------------------- Win32
    const uint EVENT_SYSTEM_MENUPOPUPSTART = 0x0006, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    const uint WM_CANCELMODE = 0x001F, WM_INITMENUPOPUP = 0x0117, LVM_GETSELECTEDCOUNT = 0x1032;
    const uint SWP_HIDEWINDOW = 0x80, SWP_NOMOVE = 2, SWP_NOSIZE = 1, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10;
    const uint MIIM_STATE = 1, MIIM_ID = 2, MIIM_SUBMENU = 4, MIIM_STRING = 0x40, MIIM_FTYPE = 0x100;
    const uint MFT_SEPARATOR = 0x800, MFS_DISABLED = 3, MFS_CHECKED = 8;
    const uint CMF_NORMAL = 0, CMF_EXTENDEDVERBS = 0x100;
    const uint CMIC_MASK_UNICODE = 0x4000, CMIC_MASK_PTINVOKE = 0x20000000;
    const int SWC_DESKTOP = 8, SWFO_NEEDDISPATCH = 1, SVGIO_BACKGROUND = 0;

    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint tid, ref GUITHREADINFO info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr m);
    [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr m);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMenuItemInfo(IntPtr m, uint item, bool byPosition, ref MENUITEMINFO mii);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct GUITHREADINFO
    {
        public int cbSize; public uint flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct MENUITEMINFO
    {
        public int cbSize; public uint fMask, fType, fState, wID;
        public IntPtr hSubMenu, hbmpChecked, hbmpUnchecked, dwItemData;
        public IntPtr dwTypeData; public uint cch; public IntPtr hbmpItem;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct CMINVOKECOMMANDINFOEX
    {
        public int cbSize; public uint fMask; public IntPtr hwnd;
        public IntPtr lpVerb; [MarshalAs(UnmanagedType.LPStr)] public string? lpParameters; [MarshalAs(UnmanagedType.LPStr)] public string? lpDirectory;
        public int nShow; public uint dwHotKey; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.LPStr)] public string? lpTitle; public IntPtr lpVerbW;
        public string? lpParametersW, lpDirectoryW, lpTitleW;
        public Native.POINT ptInvoke;
    }

    // ---------------------------------------------------------------- Kabuk COM arayüzleri
    [ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr cmd, uint type, IntPtr reserved, IntPtr name, uint cch);
    }

    [ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(UIntPtr cmd, uint type, IntPtr reserved, IntPtr name, uint cch);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
    }

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IShellWindows
    {
        int Count { get; }
        [return: MarshalAs(UnmanagedType.IDispatch)] object Item(object index);
        [return: MarshalAs(UnmanagedType.IUnknown)] object _NewEnum();
        int Register([MarshalAs(UnmanagedType.IDispatch)] object pid, int hwnd, int swClass);
        int RegisterPending(int threadId, ref object loc, ref object locRoot, int swClass);
        void Revoke(int cookie);
        void OnNavigate(int cookie, ref object loc);
        void OnActivated(int cookie, bool active);
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW(ref object loc, ref object? locRoot, int swClass, out int hwnd, int options);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid riid, out IntPtr ppv);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellBrowser
    {
        [PreserveSig] int GetWindow(out IntPtr hwnd);
        [PreserveSig] int ContextSensitiveHelp(bool enter);
        [PreserveSig] int InsertMenusSB(IntPtr shared, IntPtr widths);
        [PreserveSig] int SetMenuSB(IntPtr shared, IntPtr holemenu, IntPtr active);
        [PreserveSig] int RemoveMenusSB(IntPtr shared);
        [PreserveSig] int SetStatusTextSB(IntPtr text);
        [PreserveSig] int EnableModelessSB(bool enable);
        [PreserveSig] int TranslateAcceleratorSB(IntPtr msg, ushort id);
        [PreserveSig] int BrowseObject(IntPtr pidl, uint flags);
        [PreserveSig] int GetViewStateStream(uint mode, out IntPtr stream);
        [PreserveSig] int GetControlWindow(uint id, out IntPtr hwnd);
        [PreserveSig] int SendControlMsg(uint id, uint msg, IntPtr w, IntPtr l, out IntPtr ret);
        [PreserveSig] int QueryActiveShellView(out IShellView view);
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellView
    {
        [PreserveSig] int GetWindow(out IntPtr hwnd);
        [PreserveSig] int ContextSensitiveHelp(bool enter);
        [PreserveSig] int TranslateAccelerator(IntPtr msg);
        [PreserveSig] int EnableModeless(bool enable);
        [PreserveSig] int UIActivate(uint state);
        [PreserveSig] int Refresh();
        [PreserveSig] int CreateViewWindow(IntPtr prev, IntPtr settings, IntPtr browser, IntPtr rect, out IntPtr hwnd);
        [PreserveSig] int DestroyViewWindow();
        [PreserveSig] int GetCurrentInfo(IntPtr settings);
        [PreserveSig] int AddPropertySheetPages(uint reserved, IntPtr add, IntPtr lparam);
        [PreserveSig] int SaveViewState();
        [PreserveSig] int SelectItem(IntPtr pidl, uint flags);
        [PreserveSig] int GetItemObject(uint item, ref Guid riid, out IntPtr ppv);
    }

    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr bc, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr eaten, out IntPtr pidl, IntPtr attrs);
        [PreserveSig] int EnumObjects(IntPtr hwnd, uint flags, out IntPtr enumList);
        [PreserveSig] int BindToObject(IntPtr pidl, IntPtr bc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr bc, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int CompareIDs(IntPtr lparam, IntPtr pidl1, IntPtr pidl2);
        [PreserveSig] int CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr ppv);
    }
    [DllImport("shell32.dll")] static extern int SHGetDesktopFolder(out IShellFolder folder);

    static readonly Guid CLSID_ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    static readonly Guid SID_STopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    static readonly Guid IID_IShellBrowser = new("000214E2-0000-0000-C000-000000000046");
    static readonly Guid IID_IContextMenu = new("000214E4-0000-0000-C000-000000000046");

    // ---------------------------------------------------------------- Açma / kapama
    // Sağ tık Explorer'a ulaşmadan yakalanır (Windows menüsü hiç açılmaz, titreme olmaz). Fare kancası kendi
    // iş parçacığında çalışır; sağ tuş dışındaki her olayda hemen geri döner.
    const int WH_MOUSE_LL = 14;
    const int WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205;
    const uint LLMHF_INJECTED = 1, WM_QUIT = 0x0012;
    const uint LVM_HITTEST = 0x1012, SMTO_ABORTIFHUNG = 2;
    delegate IntPtr LowLevelProc(int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, LowLevelProc proc, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.POINT p);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref Native.POINT p);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern UIntPtr SetTimer(IntPtr h, UIntPtr id, uint ms, IntPtr proc);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr VirtualAllocEx(IntPtr p, IntPtr addr, UIntPtr size, uint type, uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFreeEx(IntPtr p, IntPtr addr, UIntPtr size, uint type);
    [DllImport("kernel32.dll")] static extern bool WriteProcessMemory(IntPtr p, IntPtr addr, byte[] buf, UIntPtr size, out UIntPtr written);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr p, IntPtr addr, byte[] buf, UIntPtr size, out UIntPtr read);
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public Native.POINT pt; }
    [StructLayout(LayoutKind.Sequential)] struct MSLL { public Native.POINT pt; public uint mouseData, flags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public MOUSEINPUT mi; } // x64: 40 bayt (fare birleşimin en büyüğü)

    static Thread? thread;
    static uint threadId;
    static LowLevelProc? proc;
    static IntPtr swallowView; // sağ tuşa basılırken masaüstüydü: bırakınca bizim menü açılır

    public static void Start()
    {
        if (!App.Config.MacDesktopMenu || thread != null) return;
        proc ??= Hook;
        thread = new Thread(() =>
        {
            threadId = GetCurrentThreadId();
            var h = SetWindowsHookEx(WH_MOUSE_LL, proc, Native.GetModuleHandle(null), 0);
            // Windows, geç yanıt veren fare kancasını haber vermeden kaldırabilir: dakikada bir yenile
            SetTimer(IntPtr.Zero, UIntPtr.Zero, 60_000, IntPtr.Zero);
            while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
            {
                if (m.message != 0x0113 /*WM_TIMER*/) continue;
                if (h != IntPtr.Zero) UnhookWindowsHookEx(h);
                h = SetWindowsHookEx(WH_MOUSE_LL, proc, Native.GetModuleHandle(null), 0);
            }
            if (h != IntPtr.Zero) UnhookWindowsHookEx(h);
        }) { IsBackground = true, Name = "Masaüstü sağ tık" };
        thread.Start();
    }

    public static void Stop()
    {
        if (thread == null) return;
        PostThreadMessage(threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        thread.Join(1000);
        thread = null;
    }

    static string ClassOf(IntPtr h)
    {
        var sb = new StringBuilder(64);
        GetClassName(h, sb, 64);
        return sb.ToString();
    }

    /// <summary>Masaüstünün simge görünümü mü (Progman / WorkerW içindeki SHELLDLL_DefView ya da onun listesi)?</summary>
    static IntPtr DesktopView(IntPtr h)
    {
        for (int i = 0; i < 3 && h != IntPtr.Zero; i++, h = GetParent(h))
        {
            if (ClassOf(h) != "SHELLDLL_DefView") continue;
            var top = GetParent(h);
            string c = ClassOf(top);
            return c is "Progman" or "WorkerW" ? h : IntPtr.Zero;
        }
        return IntPtr.Zero;
    }

    static volatile bool menuOpen;
    static readonly uint ownPid = (uint)Environment.ProcessId;

    static IntPtr Hook(int code, IntPtr wParam, IntPtr lParam)
    {
        // Menü açıkken menünün dışına (sol/orta) tıklanınca kapat; sağ tık aşağıda ayrıca işlenir
        if (code == 0 && menuOpen && ((int)wParam == 0x0201 || (int)wParam == 0x0207 || (int)wParam == WM_RBUTTONDOWN))
        {
            try
            {
                var ms = Marshal.PtrToStructure<MSLL>(lParam);
                GetWindowThreadProcessId(WindowFromPoint(ms.pt), out uint pid);
                if (pid != ownPid)
                    Application.Current?.Dispatcher.BeginInvoke(() => { if (openMenu != null) Dismiss(openMenu); });
            }
            catch { }
        }
        if (code == 0 && ((int)wParam == WM_RBUTTONDOWN || (int)wParam == WM_RBUTTONUP))
        {
            try
            {
                var ms = Marshal.PtrToStructure<MSLL>(lParam);
                if ((ms.flags & LLMHF_INJECTED) == 0) // geri gönderdiğimiz tıklama Windows'a gitsin
                {
                    if ((int)wParam == WM_RBUTTONDOWN)
                    {
                        swallowView = IntPtr.Zero;
                        var hwnd = WindowFromPoint(ms.pt);
                        var view = DesktopView(hwnd);
                        if (view != IntPtr.Zero && ClassOf(hwnd) == "SysListView32" && !OverIcon(hwnd, ms.pt) && !ShiftDown())
                        {
                            swallowView = view;
                            var pt = ms.pt;
                            // Menü tuşa basılınca hazırlanmaya başlar; bırakınca hazırdır
                            Application.Current?.Dispatcher.BeginInvoke(() => Prepare(view, pt));
                            return (IntPtr)1; // Explorer'a gitmesin
                        }
                    }
                    else if (swallowView != IntPtr.Zero)
                    {
                        var view = swallowView;
                        var pt = ms.pt;
                        swallowView = IntPtr.Zero;
                        Application.Current?.Dispatcher.BeginInvoke(() => ShowPrepared(view, pt));
                        return (IntPtr)1;
                    }
                }
            }
            catch { swallowView = IntPtr.Zero; }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    // Shift + sağ tık (genişletilmiş menü) Windows'ta kalsın
    static bool ShiftDown() => GetKeyState(0x10) < 0;

    /// <summary>Tıklanan noktada simge var mı? (Explorer'ın listesine sorulur; yanıt gelmezse "var" sayılır)</summary>
    static bool OverIcon(IntPtr list, Native.POINT screen)
    {
        GetWindowThreadProcessId(list, out uint pid);
        IntPtr proc = OpenProcess(0x0008 | 0x0010 | 0x0020 /*VM_OPERATION|VM_READ|VM_WRITE*/, false, pid);
        if (proc == IntPtr.Zero) return true;
        IntPtr mem = IntPtr.Zero;
        try
        {
            var pt = screen;
            ScreenToClient(list, ref pt);
            var buf = new byte[24]; // LVHITTESTINFO: POINT pt, UINT flags, int iItem, iSubItem, iGroup
            BitConverter.GetBytes(pt.X).CopyTo(buf, 0);
            BitConverter.GetBytes(pt.Y).CopyTo(buf, 4);
            mem = VirtualAllocEx(proc, IntPtr.Zero, (UIntPtr)24, 0x3000 /*COMMIT|RESERVE*/, 0x04 /*READWRITE*/);
            if (mem == IntPtr.Zero || !WriteProcessMemory(proc, mem, buf, (UIntPtr)24, out _)) return true;
            if (SendMessageTimeout(list, LVM_HITTEST, IntPtr.Zero, mem, SMTO_ABORTIFHUNG, 60, out var index) == IntPtr.Zero) return true;
            return (int)index >= 0;
        }
        finally
        {
            if (mem != IntPtr.Zero) VirtualFreeEx(proc, mem, UIntPtr.Zero, 0x8000 /*RELEASE*/);
            CloseHandle(proc);
        }
    }

    static ContextMenu? prepared, openMenu;

    static void Prepare(IntPtr view, Native.POINT pt)
    {
        App.Perf("sağ tık: hazırla");
        prepared = Build(view, pt);
        App.Perf("sağ tık: hazır");
    }

    static void ShowPrepared(IntPtr view, Native.POINT pt)
    {
        var menu = prepared;
        prepared = null;
        if (menu != null)
        {
            // Önceki menü hâlâ açıksa önce kapansın; kapanırken fareyi bırakması yenisini de kapatmasın
            if (openMenu is { IsOpen: true } old)
            {
                Dismiss(old);
                Application.Current.Dispatcher.BeginInvoke(() => Open(menu), DispatcherPriority.Background);
            }
            else Open(menu);
            return;
        }
        // Bizim menü kurulamadı: sağ tıklamayı Windows'a geri ver (kendi menüsü açılsın)
        var down = new INPUT { type = 0, mi = new MOUSEINPUT { flags = 0x0008 /*RIGHTDOWN*/ } };
        var up = new INPUT { type = 0, mi = new MOUSEINPUT { flags = 0x0010 /*RIGHTUP*/ } };
        SendInput(2, new[] { down, up }, Marshal.SizeOf<INPUT>());
    }

    // ---------------------------------------------------------------- Windows menüsünü bizimkine çevirme
    static IContextMenu? current;
    static IContextMenu2? current2;
    static IntPtr currentMenu;

    /// <summary>Menüyü kurar (henüz açmaz). Kurulamazsa null.</summary>
    static ContextMenu? Build(IntPtr view, Native.POINT pt)
    {
        try
        {
            Release();
            // 1) Masaüstü görünümünün kendi menüsü (Görünüm, Sırala dahil) — uzak COM; olmazsa
            // 2) Masaüstü klasörünün arka plan menüsü (bizim süreçte; Görünüm/Sırala yok, onları biz ekleriz)
            bool full = true;
            var cm = Try(BackgroundMenu, "görünüm menüsü");
            if (cm == null) { cm = Try(FolderMenu, "klasör menüsü"); full = false; }
            if (cm == null) return null;
            IntPtr hmenu = CreatePopupMenu();
            int hr = cm.QueryContextMenu(hmenu, 0, 1, 0x7FFF, CMF_NORMAL);
            if (hr < 0) { App.Log($"Masaüstü menüsü: QueryContextMenu 0x{hr:X8}"); DestroyMenu(hmenu); Marshal.ReleaseComObject(cm); return null; }
            current = cm;
            current2 = cm as IContextMenu2;
            currentMenu = hmenu;

            // İmleç menünün içinde kalsın: köşe yuvarlak (saydam) olduğundan imleç tam köşedeyken fare masaüstüne
            // "geçiyor", menü fareyi kaybedip hemen kapanıyordu
            var menu = new ContextMenu { Placement = PlacementMode.MousePoint, HorizontalOffset = -8, VerticalOffset = -8 };
            if (!full) AddViewItems(menu.Items, view);
            Fill(menu.Items, hmenu, view, pt);
            if (menu.Items.Count == 0) { Release(); return null; }
            // Kapanınca sadece kendi kabuk nesnelerini bırakır: menü açıkken başka yere sağ tıklanınca yeni menü
            // önce hazırlanır, eskisinin kapanışı yenisini silmesin
            var mine = cm;
            menu.Closed += (_, _) => Dispatcher.CurrentDispatcher.BeginInvoke(() => { if (current == mine && !menu.IsOpen) Release(); }, DispatcherPriority.Background);
            menu.Opened += (_, _) =>
            {
                // Klavye (ok tuşları, Esc) çalışsın: menü öne gelsin. Sahte Alt tuşu kullanılmaz (Native.ForceForeground):
                // Alt basışı açılan menüyü hemen kapatıyordu (masaüstüne sol tık yapılmamışsa izin alınamayıp Alt'a düşüyordu)
                if (PresentationSource.FromVisual(menu) is HwndSource src) Foreground(src.Handle);
            };
            return menu;
        }
        catch (Exception ex) { App.Log(ex); Release(); return null; }
    }

    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);

    static void Foreground(IntPtr h)
    {
        var fg = Native.GetForegroundWindow();
        if (fg == h) return;
        uint me = GetCurrentThreadId();
        uint other = fg != IntPtr.Zero ? Native.GetWindowThreadProcessId(fg, out _) : 0;
        bool attached = other != 0 && other != me && AttachThreadInput(me, other, true);
        try { Native.SetForegroundWindow(h); }
        finally { if (attached) AttachThreadInput(me, other, false); }
    }

    static ContextMenu? dismissing;
    static int stackLogs;

    /// <summary>Menüyü biz kapatıyoruz (dışarı tık, Esc, öğe seçimi, yeni menü).</summary>
    static void Dismiss(ContextMenu menu)
    {
        dismissing = menu;
        menu.IsOpen = false;
    }

    static void Open(ContextMenu menu)
    {
        // Menüyü bizden başkası (WPF/Windows) hemen kapatırsa: kimin kapattığını kaydet ve yeniden aç
        int reopened = 0;
        long openedAt = Environment.TickCount64;
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ContextMenu.IsOpenProperty, typeof(ContextMenu))
            .AddValueChanged(menu, (_, _) =>
            {
                if (menu.IsOpen || dismissing == menu) return;
                if (Environment.TickCount64 - openedAt > 1500 || reopened >= 3) return;
                if (stackLogs++ < 3) App.Log("Masaüstü menüsünü kapatan:\n" + Environment.StackTrace);
                reopened++;
                menu.Dispatcher.BeginInvoke(() =>
                {
                    if (dismissing == menu || (openMenu != null && openMenu != menu)) return;
                    openMenu = menu;
                    menu.IsOpen = true;
                }, DispatcherPriority.Input);
            });
        openMenu = menu;
        var opened = Environment.TickCount64;
        menu.Closed += (_, _) =>
        {
            if (openMenu == menu) openMenu = null;
            if (Environment.TickCount64 - opened < 300) App.Log($"Masaüstü menüsü hemen kapandı ({Environment.TickCount64 - opened} ms)");
        };
        // WPF menüsü fareyi yakalayamayınca (MacStyle önde değilken) hemen kapanıyordu: kendisi kapanmasın,
        // dışarı tıklanınca biz kapatırız (fare kancası), öğe seçilince de kapanır
        menu.StaysOpen = true;
        menu.AddHandler(MenuItem.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is MenuItem { HasItems: false }) Dismiss(menu);
        }));
        menu.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) Dismiss(menu); };
        menu.Opened += (_, _) => menuOpen = true;
        menu.Closed += (_, _) => menuOpen = openMenu is { IsOpen: true };
        try { menu.IsOpen = true; }
        catch (Exception ex) { App.Log(ex); Release(); }
    }

    static IContextMenu? Try(Func<IContextMenu?> get, string what)
    {
        try { return get(); }
        catch (Exception ex) { App.Log($"Masaüstü menüsü ({what}): {ex.Message}"); return null; }
    }

    static IContextMenu? FolderMenu()
    {
        if (SHGetDesktopFolder(out var desktop) != 0 || desktop == null) return null;
        Guid iid = IID_IContextMenu;
        if (desktop.CreateViewObject(GetShellWindow(), ref iid, out var p) != 0 || p == IntPtr.Zero) return null;
        try { return (IContextMenu)Marshal.GetObjectForIUnknown(p); }
        finally { Marshal.Release(p); }
    }

    /// <summary>Klasör menüsünde olmayan, masaüstüne ait öğeler: Yenile ve simgeleri göster/gizle.</summary>
    static void AddViewItems(ItemCollection items, IntPtr view)
    {
        var list = FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
        var refresh = new MenuItem { Header = "Yenile", InputGestureText = "F5" };
        refresh.Click += (_, _) =>
        {
            PostMessage(list != IntPtr.Zero ? list : view, 0x0100 /*WM_KEYDOWN*/, (IntPtr)0x74 /*VK_F5*/, IntPtr.Zero);
            PostMessage(list != IntPtr.Zero ? list : view, 0x0101 /*WM_KEYUP*/, (IntPtr)0x74, IntPtr.Zero);
        };
        var icons = new MenuItem { Header = "Masaüstü simgelerini göster", IsCheckable = true, IsChecked = list != IntPtr.Zero && Native.IsWindowVisible(list) };
        icons.Click += (_, _) => PostMessage(view, 0x0111 /*WM_COMMAND*/, (IntPtr)0x7402, IntPtr.Zero); // Explorer'ın kendi "simgeleri göster" komutu
        items.Add(refresh);
        items.Add(icons);
        items.Add(new Separator());
    }

    /// <summary>Masaüstü görünümünün arka plan menüsü (Explorer'daki gerçek görünümden, uzak COM ile).</summary>
    // Masaüstü görünümü önbellekte: her sağ tıkta Explorer'a 5 ayrı çağrı yapılmasın (gecikmenin sebebi)
    static IShellView? cachedView;

    static IContextMenu? BackgroundMenu()
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                cachedView ??= FindDesktopView();
                if (cachedView == null) return null;
                Guid cmIid = IID_IContextMenu;
                if (cachedView.GetItemObject(SVGIO_BACKGROUND, ref cmIid, out var pcm) != 0 || pcm == IntPtr.Zero) throw new COMException("GetItemObject");
                try { return (IContextMenu)Marshal.GetObjectForIUnknown(pcm); }
                finally { Marshal.Release(pcm); }
            }
            catch when (attempt == 0) { cachedView = null; } // Explorer yeniden başladıysa: bir kez baştan bul
        }
        return null;
    }

    static IShellView? FindDesktopView()
    {
        var type = Type.GetTypeFromCLSID(CLSID_ShellWindows);
        if (type == null || Activator.CreateInstance(type) is not IShellWindows windows) return null;
        object loc = 0;     // CSIDL_DESKTOP
        object? root = null; // VT_EMPTY
        var disp = windows.FindWindowSW(ref loc, ref root, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH);
        if (disp is not IServiceProvider sp) return null;
        Guid sid = SID_STopLevelBrowser, iid = IID_IShellBrowser;
        if (sp.QueryService(ref sid, ref iid, out var pBrowser) != 0 || pBrowser == IntPtr.Zero) return null;
        try
        {
            var browser = (IShellBrowser)Marshal.GetObjectForIUnknown(pBrowser);
            return browser.QueryActiveShellView(out var shellView) == 0 ? shellView : null;
        }
        finally { Marshal.Release(pBrowser); }
    }

    static void Fill(ItemCollection items, IntPtr hmenu, IntPtr view, Native.POINT pt)
    {
        int count = GetMenuItemCount(hmenu);
        bool lastWasSeparator = true;
        for (uint i = 0; i < count; i++)
        {
            var buf = Marshal.AllocHGlobal(520);
            try
            {
                var mii = new MENUITEMINFO
                {
                    cbSize = Marshal.SizeOf<MENUITEMINFO>(), fMask = MIIM_FTYPE | MIIM_STATE | MIIM_ID | MIIM_SUBMENU | MIIM_STRING,
                    dwTypeData = buf, cch = 259,
                };
                if (!GetMenuItemInfo(hmenu, i, true, ref mii)) continue;
                if ((mii.fType & MFT_SEPARATOR) != 0)
                {
                    if (!lastWasSeparator) items.Add(new Separator());
                    lastWasSeparator = true;
                    continue;
                }
                string text = Marshal.PtrToStringUni(buf) ?? "";
                if (text.Length == 0) continue; // sahibi çizen (owner-draw) öğe: yazısı yok
                // "&Yenile" → "Yenile", "Kopyala\tCtrl+C" → başlık + kısayol
                string gesture = "";
                int tab = text.IndexOf('\t');
                if (tab >= 0) { gesture = text[(tab + 1)..]; text = text[..tab]; }
                text = text.Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&");

                var item = new MenuItem
                {
                    Header = text, InputGestureText = gesture,
                    IsEnabled = (mii.fState & MFS_DISABLED) == 0,
                    IsChecked = (mii.fState & MFS_CHECKED) != 0,
                };
                if (mii.hSubMenu != IntPtr.Zero)
                {
                    // Alt menüler (Yeni, Görünüm...) Windows'ta açılırken doldurulur: biz de açılırken dolduruyoruz
                    var sub = mii.hSubMenu;
                    uint index = i;
                    item.Items.Add(new MenuItem { Header = "…", IsEnabled = false });
                    bool filled = false;
                    item.SubmenuOpened += (_, e) =>
                    {
                        if (filled || e.OriginalSource != item) return;
                        filled = true;
                        try { current2?.HandleMenuMsg(WM_INITMENUPOPUP, sub, (IntPtr)index); } catch { }
                        item.Items.Clear();
                        Fill(item.Items, sub, view, pt);
                        if (item.Items.Count == 0) item.Items.Add(new MenuItem { Header = "(boş)", IsEnabled = false });
                    };
                }
                else
                {
                    uint id = mii.wID;
                    item.Click += (_, _) => Invoke(id, view, pt);
                }
                items.Add(item);
                lastWasSeparator = false;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        if (items.Count > 0 && items[^1] is Separator) items.RemoveAt(items.Count - 1);
    }

    static void Invoke(uint id, IntPtr view, Native.POINT pt)
    {
        if (current == null || id < 1) return;
        try
        {
            var info = new CMINVOKECOMMANDINFOEX
            {
                cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
                fMask = CMIC_MASK_UNICODE | CMIC_MASK_PTINVOKE,
                hwnd = view,
                lpVerb = (IntPtr)(id - 1), lpVerbW = (IntPtr)(id - 1),
                nShow = 1 /*SW_SHOWNORMAL*/,
                ptInvoke = pt,
            };
            int hr = current.InvokeCommand(ref info);
            if (hr < 0) App.Log($"Masaüstü menüsü komutu çalışmadı: 0x{hr:X8}");
        }
        catch (Exception ex) { App.Log(ex); }
    }

    static void Release()
    {
        if (currentMenu != IntPtr.Zero) { DestroyMenu(currentMenu); currentMenu = IntPtr.Zero; }
        if (current != null) { try { Marshal.ReleaseComObject(current); } catch { } }
        current = null;
        current2 = null;
    }
}
