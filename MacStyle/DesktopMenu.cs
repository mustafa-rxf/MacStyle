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
    const uint CMF_NORMAL = 0, CMF_CANRENAME = 0x10, CMF_EXTENDEDVERBS = 0x100;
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
        [PreserveSig] int GetAttributesOf(uint cidl, IntPtr apidl, ref uint inOut);
        [PreserveSig] int GetUIObjectOf(IntPtr hwndOwner, uint cidl, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, ref Guid riid, IntPtr reserved, out IntPtr ppv);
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

    // Aynı fare kancası Genie efektine de haber verir (pencerenin "küçült" düğmesi)
    static bool Wanted => App.Config.MacDesktopMenu || App.Config.Genie;
    public static void Refresh() { if (Wanted) Start(); else Stop(); }

    public static void Start()
    {
        if (!Wanted || thread != null) return;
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

    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);

    /// <summary>
    /// Tıklanan pencere bir klasör görünümü mü (SHELLDLL_DefView)? Masaüstü (Progman / WorkerW) ya da Dosya Gezgini
    /// (CabinetWClass). Gezginde öğelerin olduğu alan DirectUIHWND, masaüstünde SysListView32.
    /// </summary>
    static IntPtr ShellViewOf(IntPtr h, out bool desktop)
    {
        desktop = false;
        string cls = ClassOf(h);
        if (cls is not ("SysListView32" or "DirectUIHWND")) return IntPtr.Zero;
        for (int i = 0; i < 4 && h != IntPtr.Zero; i++, h = GetParent(h))
        {
            if (ClassOf(h) != "SHELLDLL_DefView") continue;
            string top = ClassOf(GetAncestor(h, 2 /*GA_ROOT*/));
            desktop = top is "Progman" or "WorkerW";
            return desktop || top == "CabinetWClass" ? h : IntPtr.Zero;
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
        if (code == 0 && (int)wParam is 0x0201 or 0x0202 /*sol tuş basıldı / bırakıldı*/)
        {
            try { Genie.OnMouse((int)wParam == 0x0201, Marshal.PtrToStructure<MSLL>(lParam).pt); }
            catch { }
        }
        if (code == 0 && App.Config.MacDesktopMenu && ((int)wParam == WM_RBUTTONDOWN || (int)wParam == WM_RBUTTONUP))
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
                        var view = ShellViewOf(hwnd, out bool desktop);
                        if (view != IntPtr.Zero && !ShiftDown())
                        {
                            swallowView = view;
                            var pt = ms.pt;
                            // Masaüstünde boş yer: hemen (bizim süreçte) kurulur. Simge ya da Gezgin: ne tıklandığı
                            // arka planda bulunur (UI Automation + kabuk), menü bırakınca kurulur
                            if (desktop && !OverIcon(hwnd, ms.pt))
                            {
                                var t = new Target(view, pt, true, null, null);
                                pending = Task.FromResult<Target?>(t);
                            }
                            else pending = Task.Run(() => Find(view, pt, desktop));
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

    static ContextMenu? openMenu;
    static volatile Task<Target?>? pending;

    /// <param name="Paths">Seçili öğeler (null: klasörün boş yeri)</param>
    /// <param name="Folder">Gezgindeki klasör (masaüstünde null)</param>
    record Target(IntPtr View, Native.POINT Pt, bool Desktop, string[]? Paths, string? Folder);

    static async void ShowPrepared(IntPtr view, Native.POINT pt)
    {
        ContextMenu? menu = null;
        try
        {
            var task = pending;
            pending = null;
            if (task != null && await Task.WhenAny(task, Task.Delay(2000)) == task && task.Result is { } target)
            {
                App.Perf("sağ tık: hedef bulundu");
                menu = Build(target);
                App.Perf("sağ tık: menü kuruldu");
            }
        }
        catch (Exception ex) { App.Log(ex); }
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
    // Explorer'ın kendi menü nesnesi süreçler arası taşınamıyor (IContextMenu'nun aracısı yok): menü bizim süreçte,
    // tıklanan öğelerin/klasörün yolundan kurulur
    static ContextMenu? Build(Target t)
    {
        var view = t.View;
        var pt = t.Pt;
        try
        {
            Release();
            bool items = t.Paths is { Length: > 0 };
            var cm = items ? Try(() => ItemsMenu(t.Paths!, view), "öğe menüsü")
                : t.Folder != null ? Try(() => BackgroundOf(t.Folder, view), "klasör menüsü")
                : Try(FolderMenu, "masaüstü menüsü");
            if (cm == null) return null;
            IntPtr hmenu = CreatePopupMenu();
            int hr = cm.QueryContextMenu(hmenu, 0, 1, 0x7FFF, CMF_NORMAL | (items ? CMF_CANRENAME : 0));
            if (hr < 0) { App.Log($"Masaüstü menüsü: QueryContextMenu 0x{hr:X8}"); DestroyMenu(hmenu); Marshal.ReleaseComObject(cm); return null; }
            current = cm;
            current2 = cm as IContextMenu2;
            currentMenu = hmenu;

            // İmleç menünün içinde kalsın: köşe yuvarlak (saydam) olduğundan imleç tam köşedeyken fare masaüstüne
            // "geçiyor", menü fareyi kaybedip hemen kapanıyordu
            var menu = new ContextMenu { Placement = PlacementMode.MousePoint, HorizontalOffset = -8, VerticalOffset = -8 };
            if (!items) AddViewItems(menu.Items, view, t.Desktop);
            Fill(menu.Items, hmenu, view, pt);
            if (menu.Items.Count == 0) { Release(); return null; }
            // Kapanınca sadece kendi kabuk nesnelerini bırakır: menü açıkken başka yere sağ tıklanınca yeni menü
            // önce hazırlanır, eskisinin kapanışı yenisini silmesin
            var mine = cm;
            menu.Closed += (_, _) => Dispatcher.CurrentDispatcher.BeginInvoke(() => { if (current == mine && !menu.IsOpen) Release(); }, DispatcherPriority.Background);
            // Menü açılınca öne alınmaz: öne alma klavye odağını menüden çıkarıyor, WPF de menüyü hemen kapatıyordu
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
    static void AddViewItems(ItemCollection items, IntPtr view, bool desktop)
    {
        var list = FindWindowEx(view, IntPtr.Zero, desktop ? "SysListView32" : "DirectUIHWND", null);
        var refresh = new MenuItem { Header = "Yenile", InputGestureText = "F5" };
        refresh.Click += (_, _) =>
        {
            PostMessage(list != IntPtr.Zero ? list : view, 0x0100 /*WM_KEYDOWN*/, (IntPtr)0x74 /*VK_F5*/, IntPtr.Zero);
            PostMessage(list != IntPtr.Zero ? list : view, 0x0101 /*WM_KEYUP*/, (IntPtr)0x74, IntPtr.Zero);
        };
        var icons = new MenuItem { Header = "Masaüstü simgelerini göster", IsCheckable = true, IsChecked = list != IntPtr.Zero && Native.IsWindowVisible(list) };
        icons.Click += (_, _) => PostMessage(view, 0x0111 /*WM_COMMAND*/, (IntPtr)0x7402, IntPtr.Zero); // Explorer'ın kendi "simgeleri göster" komutu
        items.Add(refresh);
        if (desktop) items.Add(icons);
        items.Add(new Separator());
    }

    // ---------------------------------------------------------------- Ne tıklandı? (arka plan iş parçacığında)
    // Gezginin klasör görünümü (pencere tutamacına göre) önbellekte: her sağ tıkta tüm pencereler taranmasın
    static readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, object> documents = new();

    static Target? Find(IntPtr view, Native.POINT pt, bool desktop)
    {
        try
        {
            int kind = Classify(pt);
            if (kind < 0) return null; // sütun başlığı, kaydırma çubuğu...: Windows'un kendi menüsü
            object? doc = DocumentOf(view, desktop);
            if (doc == null) return null;
            string? folder = desktop ? null : Prop(Prop(Prop(doc, "Folder"), "Self"), "Path") as string;
            if (kind == 0) return desktop || folder != null ? new Target(view, pt, desktop, null, folder) : null;
            var selected = Call(doc, "SelectedItems");
            int n = Prop(selected, "Count") is int c ? c : 0;
            var paths = new List<string>();
            for (int i = 0; i < n; i++)
                if (Prop(Call(selected, "Item", i), "Path") is string path && path.Length > 0) paths.Add(path);
            return paths.Count > 0 ? new Target(view, pt, desktop, paths.ToArray(), folder) : null;
        }
        catch (Exception ex)
        {
            documents.TryRemove(view, out _);
            App.Log($"Sağ tık menüsü (hedef): {ex.Message}");
            return null;
        }
    }

    /// <summary>Hızlı Bakış: görünümde seçili ilk öğenin yolu.</summary>
    internal static string? FirstSelected(IntPtr view, bool desktop)
    {
        try
        {
            var selected = DocumentOf(view, desktop) is { } doc ? Call(doc, "SelectedItems") : null;
            return Prop(selected, "Count") is int n && n > 0 ? Prop(Call(selected, "Item", 0), "Path") as string : null;
        }
        catch (Exception ex)
        {
            documents.TryRemove(view, out _);
            App.Log($"Hızlı Bakış (seçili dosya): {ex.Message}");
            return null;
        }
    }

    /// <summary>1: öğe (gerekirse seçilir), 0: boş yer, -1: başka bir şey (başlık, kaydırma çubuğu).</summary>
    static int Classify(Native.POINT pt)
    {
        var el = System.Windows.Automation.AutomationElement.FromPoint(new Point(pt.X, pt.Y));
        var walker = System.Windows.Automation.TreeWalker.ControlViewWalker;
        for (int i = 0; el != null && i < 8; i++, el = walker.GetParent(el))
        {
            var ct = el.Current.ControlType;
            if (ct == System.Windows.Automation.ControlType.ListItem || ct == System.Windows.Automation.ControlType.DataItem)
            {
                // Windows gibi: seçili olmayan öğeye sağ tıklayınca yalnız o seçilir; seçiliyse seçim korunur
                if (el.TryGetCurrentPattern(System.Windows.Automation.SelectionItemPattern.Pattern, out var p)
                    && p is System.Windows.Automation.SelectionItemPattern sel && !sel.Current.IsSelected)
                    sel.Select();
                return 1;
            }
            if (ct == System.Windows.Automation.ControlType.Header || ct == System.Windows.Automation.ControlType.HeaderItem
                || ct == System.Windows.Automation.ControlType.ScrollBar || ct == System.Windows.Automation.ControlType.Thumb)
                return -1;
            if (ct == System.Windows.Automation.ControlType.List) return 0;
        }
        return 0;
    }

    /// <summary>Görünümün kabuk otomasyon nesnesi (ShellFolderView: Folder, SelectedItems).</summary>
    static object? DocumentOf(IntPtr view, bool desktop)
    {
        if (documents.TryGetValue(view, out var cached))
        {
            if (Native.IsWindow(view)) return cached;
            documents.TryRemove(view, out _);
        }
        return shell.Value.Invoke(() => FindDocument(view, desktop));
    }

    // Görünümün penceresini sormak (IOleWindow::GetWindow) "giriş eşzamanlı" bir çağrıdır: Windows bunu yalnızca STA iş
    // parçacığından kabul eder, havuzdan (MTA) sorulunca 0x8001010D verir. Kabuk nesneleri bu iş parçacığında alınır.
    static readonly Lazy<System.Windows.Threading.Dispatcher> shell = new(() =>
    {
        var ready = new TaskCompletionSource<System.Windows.Threading.Dispatcher>();
        var t = new Thread(() => { ready.SetResult(System.Windows.Threading.Dispatcher.CurrentDispatcher); System.Windows.Threading.Dispatcher.Run(); }) { IsBackground = true, Name = "Gezgin görünümleri" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return ready.Task.Result;
    });

    static object? FindDocument(IntPtr view, bool desktop)
    {
        var type = Type.GetTypeFromCLSID(CLSID_ShellWindows);
        if (type == null || Activator.CreateInstance(type) is not IShellWindows windows) return null;
        object? doc = null;
        if (desktop)
        {
            object loc = 0;     // CSIDL_DESKTOP
            object? root = null; // VT_EMPTY
            doc = Prop(windows.FindWindowSW(ref loc, ref root, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH), "Document");
        }
        else
        {
            for (int i = 0, n = windows.Count; i < n && doc == null; i++)
            {
                object? w = null;
                try { w = windows.Item(i); } catch (Exception ex) { App.Perf($"kabuk penceresi {i}: {ex.Message}"); }
                if (w is not IServiceProvider sp) continue;
                // Sekmeli Gezgin'de aynı pencerede birden çok görünüm var: etkin görünümün penceresi eşleşmeli
                Guid sid = SID_STopLevelBrowser, iid = IID_IShellBrowser;
                int hr = sp.QueryService(ref sid, ref iid, out var pBrowser);
                App.Perf($"kabuk penceresi {i}/{n}: 0x{hr:X}");
                if (hr != 0 || pBrowser == IntPtr.Zero) continue;
                try
                {
                    var browser = (IShellBrowser)Marshal.GetObjectForIUnknown(pBrowser);
                    int q = browser.QueryActiveShellView(out var sv), g = -1; IntPtr h = IntPtr.Zero;
                    if (q == 0 && sv != null) g = sv.GetWindow(out h);
                    App.Perf($"  görünüm 0x{q:X} pencere 0x{g:X} {h}");
                    if (g == 0 && h == view) { var d = Prop(w, "Document"); App.Perf($"  Document {d?.GetType().Name ?? "boş"}"); doc = d; }
                    App.Perf($"  aranan {view}, belge {doc != null}");
                }
                catch (Exception ex) { App.Perf("  " + ex.GetType().Name + " " + ex.Message); }
                finally { Marshal.Release(pBrowser); }
            }
        }
        if (doc != null) documents[view] = doc;
        return doc;
    }

    static object? Prop(object? o, string name) =>
        o?.GetType().InvokeMember(name, System.Reflection.BindingFlags.GetProperty, null, o, null);

    static object? Call(object? o, string name, params object[] args) =>
        o?.GetType().InvokeMember(name, System.Reflection.BindingFlags.InvokeMethod, null, o, args);

    // ---------------------------------------------------------------- Menü nesneleri (bizim süreçte)
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr bc, out IntPtr pidl, uint sfgaoIn, out uint sfgaoOut);
    [DllImport("shell32.dll")] static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr last);
    [DllImport("shell32.dll")] static extern IntPtr ILFindLastID(IntPtr pidl);
    [DllImport("ole32.dll")] static extern void CoTaskMemFree(IntPtr p);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    static readonly Guid IID_IShellFolder = new("000214E6-0000-0000-C000-000000000046");

    /// <summary>Seçili öğelerin menüsü (Aç, Birlikte aç, Kes, Kopyala, Sil, Yeniden adlandır, Özellikler...).</summary>
    static IContextMenu? ItemsMenu(string[] paths, IntPtr owner)
    {
        var abs = new List<IntPtr>();
        IntPtr pParent = IntPtr.Zero;
        try
        {
            foreach (var path in paths)
                if (SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) == 0 && pidl != IntPtr.Zero) abs.Add(pidl);
            if (abs.Count == 0) return null;
            Guid sf = IID_IShellFolder;
            if (SHBindToParent(abs[0], ref sf, out pParent, out _) != 0 || pParent == IntPtr.Zero) return null;
            var parent = (IShellFolder)Marshal.GetObjectForIUnknown(pParent);
            var children = abs.Select(ILFindLastID).ToArray();
            Guid cm = IID_IContextMenu;
            if (parent.GetUIObjectOf(owner, (uint)children.Length, children, ref cm, IntPtr.Zero, out var p) != 0 || p == IntPtr.Zero) return null;
            try { return (IContextMenu)Marshal.GetObjectForIUnknown(p); }
            finally { Marshal.Release(p); }
        }
        finally
        {
            if (pParent != IntPtr.Zero) Marshal.Release(pParent);
            foreach (var pidl in abs) CoTaskMemFree(pidl);
        }
    }

    /// <summary>Gezginde klasörün boş yerinin menüsü (Yeni, Yapıştır, Özellikler...).</summary>
    static IContextMenu? BackgroundOf(string folder, IntPtr owner)
    {
        if (SHGetDesktopFolder(out var desktop) != 0 || desktop == null) return null;
        if (SHParseDisplayName(folder, IntPtr.Zero, out var pidl, 0, out _) != 0 || pidl == IntPtr.Zero) return null;
        try
        {
            IShellFolder target = desktop;
            Guid sf = IID_IShellFolder;
            if (Marshal.ReadInt16(pidl) != 0 && desktop.BindToObject(pidl, IntPtr.Zero, ref sf, out var pf) == 0 && pf != IntPtr.Zero)
            {
                target = (IShellFolder)Marshal.GetObjectForIUnknown(pf);
                Marshal.Release(pf);
            }
            Guid iid = IID_IContextMenu;
            if (target.CreateViewObject(owner, ref iid, out var p) != 0 || p == IntPtr.Zero) return null;
            try { return (IContextMenu)Marshal.GetObjectForIUnknown(p); }
            finally { Marshal.Release(p); }
        }
        finally { CoTaskMemFree(pidl); }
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
            // "Yeniden adlandır" görünümün kendisinde yapılır: Gezgin'i öne alıp F2
            var verb = Marshal.AllocHGlobal(128);
            try
            {
                if (current.GetCommandString((UIntPtr)(id - 1), 4 /*GCS_VERBW*/, IntPtr.Zero, verb, 64) == 0
                    && string.Equals(Marshal.PtrToStringUni(verb), "rename", StringComparison.OrdinalIgnoreCase))
                {
                    Native.SetForegroundWindow(GetAncestor(view, 2 /*GA_ROOT*/));
                    keybd_event(0x71 /*F2*/, 0, 0, UIntPtr.Zero);
                    keybd_event(0x71, 0, 2 /*KEYUP*/, UIntPtr.Zero);
                    return;
                }
            }
            finally { Marshal.FreeHGlobal(verb); }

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
