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
    static IntPtr hook;
    static WinEventProc? proc;

    public static void Start()
    {
        if (!App.Config.MacDesktopMenu || hook != IntPtr.Zero) return;
        proc ??= OnMenuPopup;
        // Sadece menü açılış olayı: fareyi izlemez, boştayken hiç uyanmaz
        hook = SetWinEventHook(EVENT_SYSTEM_MENUPOPUPSTART, EVENT_SYSTEM_MENUPOPUPSTART, IntPtr.Zero, proc, 0, 0,
                               WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    public static void Stop()
    {
        if (hook != IntPtr.Zero) UnhookWinEvent(hook);
        hook = IntPtr.Zero;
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

    static void OnMenuPopup(IntPtr hk, uint ev, IntPtr menuWnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            // Menü masaüstü sürecinde (Explorer) mi?
            GetWindowThreadProcessId(menuWnd, out uint pid);
            GetWindowThreadProcessId(GetShellWindow(), out uint shellPid);
            if (pid == 0 || pid != shellPid) return;
            uint tid = GetWindowThreadProcessId(menuWnd, out _);
            var gti = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
            if (!GetGUIThreadInfo(tid, ref gti)) return;
            var view = DesktopView(gti.hwndMenuOwner);
            if (view == IntPtr.Zero) return;
            // Simge seçiliyse (simgeye sağ tıklandı) Windows'un menüsü kalsın
            var list = FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
            if (list != IntPtr.Zero && SendMessage(list, LVM_GETSELECTEDCOUNT, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero) return;

            // Önce bizim menüyü kur; kurulamazsa Windows'un menüsüne hiç dokunma (en kötü ihtimalle eskisi gelir)
            Native.GetCursorPos(out var pt);
            var menu = Build(view, pt);
            if (menu == null) return;
            // Windows menüsünü gizle ve kapat, yerine bizimkini aç
            SetWindowPos(menuWnd, IntPtr.Zero, 0, 0, 0, 0, SWP_HIDEWINDOW | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            PostMessage(gti.hwndMenuOwner, WM_CANCELMODE, IntPtr.Zero, IntPtr.Zero);
            var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
            t.Tick += (_, _) => { t.Stop(); Open(menu); };
            t.Start();
        }
        catch (Exception ex) { App.Log(ex); }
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

            var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
            if (!full) AddViewItems(menu.Items, view);
            Fill(menu.Items, hmenu, view, pt);
            if (menu.Items.Count == 0) { Release(); return null; }
            menu.Closed += (_, _) => Dispatcher.CurrentDispatcher.BeginInvoke(Release, DispatcherPriority.Background);
            menu.Opened += (_, _) =>
            {
                // Klavye (ok tuşları, Esc) çalışsın: menü öne gelsin
                if (PresentationSource.FromVisual(menu) is HwndSource src) Native.ForceForeground(src.Handle);
            };
            return menu;
        }
        catch (Exception ex) { App.Log(ex); Release(); return null; }
    }

    static void Open(ContextMenu menu)
    {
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
    static IContextMenu? BackgroundMenu()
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
            if (browser.QueryActiveShellView(out var shellView) != 0 || shellView == null) return null;
            Guid cmIid = IID_IContextMenu;
            if (shellView.GetItemObject(SVGIO_BACKGROUND, ref cmIid, out var pcm) != 0 || pcm == IntPtr.Zero) return null;
            try { return (IContextMenu)Marshal.GetObjectForIUnknown(pcm); }
            finally { Marshal.Release(pcm); }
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
