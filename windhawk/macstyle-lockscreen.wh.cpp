// ==WindhawkMod==
// @id              macstyle-lockscreen
// @name            MacStyle Lock Screen
// @name:tr-TR      MacStyle Kilit Ekranı
// @description     macOS-style lock screen for Windows 10 and 11: the date above a big centered clock, extras hidden
// @description:tr-TR Windows 10 ve 11 için macOS tarzı kilit ekranı: ortada büyük saat, üstünde tarih, fazlalıklar gizli
// @version         1.0.0
// @author          MacStyle (mustafa-rxf)
// @homepage        https://github.com/mustafa-rxf/MacStyle
// @include         LockApp.exe
// @architecture    x86-64
// @compilerOptions -lole32 -loleaut32 -lruntimeobject
// @license         GPL-3.0
// ==/WindhawkMod==

// ==WindhawkModReadme==
/*
# MacStyle Lock Screen

Makes the Windows lock screen (the curtain with the clock, before you sign in) look like macOS:

- the date on top, a big centered clock below it, white and semibold,
- widgets, status icons and "Learn about this picture" hidden,
- Windows' darkening of the picture removed.

Works on Windows 10 and Windows 11. The sign-in screen itself (password box) is part of the secure desktop
and is not changed. Turning the mod off puts everything back.

Part of [MacStyle](https://github.com/mustafa-rxf/MacStyle). Tip: in MacStyle turn on "Mac tarzı kilit ekranı"
so the lock screen picture is your desktop wallpaper.
*/
// ==/WindhawkModReadme==

// ==WindhawkModSettings==
/*
- clockScale: 100
  $name: Clock size (%)
  $name:tr-TR: Saat boyutu (%)
- topOffset: 9
  $name: Distance from the top (% of screen height)
  $name:tr-TR: Üstten uzaklık (ekran yüksekliğinin %'si)
- hideExtras: true
  $name: Hide widgets, status icons and picture info
  $name:tr-TR: Widget'ları, durum simgelerini ve resim bilgisini gizle
- removeDim: true
  $name: Remove the darkening of the picture
  $name:tr-TR: Resmin karartılmasını kaldır
*/
// ==/WindhawkModSettings==

#undef GetCurrentTime

#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.UI.Text.h>
#include <winrt/Windows.UI.Xaml.h>
#include <winrt/Windows.UI.Xaml.Controls.h>
#include <winrt/Windows.UI.Xaml.Media.h>

#include <algorithm>
#include <atomic>
#include <cwctype>
#include <functional>
#include <iterator>
#include <mutex>
#include <string>
#include <vector>

using namespace winrt;
using namespace winrt::Windows::UI::Xaml;
using namespace winrt::Windows::UI::Xaml::Controls;
using namespace winrt::Windows::UI::Xaml::Media;

// ---------------------------------------------------------------- Ayarlar
struct ModSettings
{
    int clockScale = 100;
    int topOffset = 9;
    bool hideExtras = true;
    bool removeDim = true;
};
static std::mutex g_settingsLock;
static ModSettings g_settings;
static std::atomic<bool> g_dirty{true}; // ayar değişti: arayüz iş parçacığında yeniden uygula

static void LoadSettings()
{
    ModSettings s;
    s.clockScale = Wh_GetIntSetting(L"clockScale");
    s.topOffset = Wh_GetIntSetting(L"topOffset");
    s.hideExtras = Wh_GetIntSetting(L"hideExtras") != 0;
    s.removeDim = Wh_GetIntSetting(L"removeDim") != 0;
    if (s.clockScale < 30 || s.clockScale > 300) s.clockScale = 100;
    if (s.topOffset < 0 || s.topOffset > 60) s.topOffset = 9;
    std::lock_guard<std::mutex> lock(g_settingsLock);
    g_settings = s;
}

static ModSettings Settings()
{
    std::lock_guard<std::mutex> lock(g_settingsLock);
    return g_settings;
}

// ---------------------------------------------------------------- Durum (sadece arayüz iş parçacığında)
// Kilit ekranındaki öğeler Windows sürümüne göre farklı adlanır (Windows 10 / 11 / 11 24H2).
static const wchar_t* const kClockNames[] = {L"Time", L"TimeText", L"ClockText"};
static const wchar_t* const kDateNames[] = {L"Date", L"DateText"};
static const wchar_t* const kExtraNames[] = {
    L"WidgetCanvasPanel", L"WidgetCanvasContainer", L"LockCreativeOverlay", L"LockBingSearchExperience",
    L"StatusProviderPanel", L"StatusProviderPanelV2", L"BadgePanel", L"DetailedStatusPanel",
};
static const wchar_t* const kDimNames[] = {L"DimmingOverlayNoPassword", L"DimmingOverlayPassword", L"DimmingOverlay"};

[[clang::no_destroy]] static TextBlock g_clock{nullptr};
[[clang::no_destroy]] static TextBlock g_date{nullptr};
[[clang::no_destroy]] static TranslateTransform g_clockMove{nullptr};
[[clang::no_destroy]] static TranslateTransform g_dateMove{nullptr};
[[clang::no_destroy]] static std::vector<std::function<void()>> g_restore; // eski değerlere dönüş (ters sırayla)
static std::wstring g_lastText;
static double g_lastW = 0, g_lastH = 0;

static std::atomic<bool> g_stop{false};
static HANDLE g_stopEvent = nullptr;
static HANDLE g_thread = nullptr;
static HHOOK g_hook = nullptr;
static HWND g_uiWnd = nullptr;
static ULONGLONG g_lastTick = 0;

// Bir özelliği değiştirmeden önce eski değerini kaydeder (mod kapanınca geri yüklenir)
template <typename T, typename Get, typename Set>
static void Change(T element, Get get, Set set)
{
    auto old = get(element);
    g_restore.push_back([element, old, set]() mutable { try { set(element, old); } catch (...) {} });
}

// ---------------------------------------------------------------- Arama
template <typename F>
static void Walk(DependencyObject const& node, F&& visit)
{
    if (!node) return;
    visit(node);
    int n = VisualTreeHelper::GetChildrenCount(node);
    for (int i = 0; i < n; ++i) Walk(VisualTreeHelper::GetChild(node, i), visit);
}

static bool NameIn(hstring const& name, const wchar_t* const* names, size_t count)
{
    for (size_t i = 0; i < count; ++i)
        if (name == names[i]) return true;
    return false;
}

// "12:34" gibi: rakam, iki nokta, rakam
static bool LooksLikeTime(std::wstring_view t)
{
    auto colon = t.find(L':');
    return colon != std::wstring_view::npos && colon > 0 && colon + 1 < t.size() && iswdigit(t[colon - 1]) && iswdigit(t[colon + 1]);
}

static void Find(UIElement const& root)
{
    TextBlock clock{nullptr}, date{nullptr}, biggestTime{nullptr};
    Walk(root, [&](DependencyObject const& d)
    {
        auto tb = d.try_as<TextBlock>();
        if (!tb) return;
        auto name = tb.Name();
        if (!clock && NameIn(name, kClockNames, std::size(kClockNames))) clock = tb;
        else if (!date && NameIn(name, kDateNames, std::size(kDateNames))) date = tb;
        if (LooksLikeTime(tb.Text().c_str()) && (!biggestTime || tb.FontSize() > biggestTime.FontSize())) biggestTime = tb;
    });
    // Adı bilinmiyorsa (başka bir Windows sürümü): en büyük "saat gibi" yazı
    if (!clock) clock = biggestTime;
    if (clock && !date)
    {
        // Tarih: saatin kardeşi olan, boş olmayan diğer yazı
        if (auto parent = VisualTreeHelper::GetParent(clock))
        {
            int n = VisualTreeHelper::GetChildrenCount(parent);
            for (int i = 0; i < n && !date; ++i)
                if (auto tb = VisualTreeHelper::GetChild(parent, i).try_as<TextBlock>())
                    if (tb != clock && !tb.Text().empty()) date = tb;
        }
    }
    g_clock = clock;
    g_date = date;
}

// ---------------------------------------------------------------- Görünüm
static void StyleText(TextBlock const& tb, double size, bool clock)
{
    Change(tb, [](TextBlock const& e) { return e.FontSize(); }, [](TextBlock const& e, double v) { e.FontSize(v); });
    Change(tb, [](TextBlock const& e) { return e.FontWeight(); }, [](TextBlock const& e, Windows::UI::Text::FontWeight v) { e.FontWeight(v); });
    Change(tb, [](TextBlock const& e) { return e.FontFamily(); }, [](TextBlock const& e, FontFamily const& v) { e.FontFamily(v); });
    Change(tb, [](TextBlock const& e) { return e.Opacity(); }, [](TextBlock const& e, double v) { e.Opacity(v); });
    Change(tb, [](TextBlock const& e) { return e.TextAlignment(); }, [](TextBlock const& e, TextAlignment v) { e.TextAlignment(v); });
    Change(tb, [](TextBlock const& e) { return e.RenderTransform(); }, [](TextBlock const& e, Transform const& v) { e.RenderTransform(v); });

    tb.FontSize(size);
    tb.FontWeight(Windows::UI::Text::FontWeights::SemiBold());
    // Windows 11'de daha yuvarlak "Variable Display", Windows 10'da Segoe UI (yoksa otomatik geçer)
    tb.FontFamily(FontFamily(L"Segoe UI Variable Display, Segoe UI"));
    tb.Opacity(clock ? 0.92 : 0.88);
    tb.TextAlignment(TextAlignment::Left); // ortalamayı biz yapıyoruz (genişlik = yazının kendisi)
}

static void HideByName(UIElement const& root, const wchar_t* const* names, size_t count, bool opacityOnly)
{
    Walk(root, [&](DependencyObject const& d)
    {
        auto fe = d.try_as<FrameworkElement>();
        if (!fe || !NameIn(fe.Name(), names, count)) return;
        if (opacityOnly)
        {
            Change(fe, [](FrameworkElement const& e) { return e.Opacity(); }, [](FrameworkElement const& e, double v) { e.Opacity(v); });
            fe.Opacity(0);
        }
        else
        {
            Change(fe, [](FrameworkElement const& e) { return e.Visibility(); }, [](FrameworkElement const& e, Visibility v) { e.Visibility(v); });
            fe.Visibility(Visibility::Collapsed);
        }
    });
}

static void RestoreAll()
{
    for (auto it = g_restore.rbegin(); it != g_restore.rend(); ++it) (*it)();
    g_restore.clear();
    g_clock = nullptr;
    g_date = nullptr;
    g_clockMove = nullptr;
    g_dateMove = nullptr;
    g_lastText.clear();
    g_lastW = g_lastH = 0;
}

// Saat ve tarih mevcut yerlerinden, ekranın ortasına (tarih üstte) taşınır. Yerleşimi değiştirmez,
// sadece kaydırır: Windows'un kendi düzeni bozulmaz, kapatınca aynen geri gelir.
static void Position(FrameworkElement const& root, ModSettings const& s)
{
    double W = root.ActualWidth(), H = root.ActualHeight();
    if (W <= 0 || H <= 0 || !g_clock) return;

    g_clockMove.X(0); g_clockMove.Y(0);
    if (g_dateMove) { g_dateMove.X(0); g_dateMove.Y(0); }
    root.UpdateLayout();

    auto pos = [&](TextBlock const& tb) { return tb.TransformToVisual(root).TransformPoint({0, 0}); };
    auto clockAt = pos(g_clock);
    double clockW = g_clock.DesiredSize().Width, clockH = g_clock.DesiredSize().Height;
    double top = H * s.topOffset / 100.0;

    double dateH = 0;
    if (g_date)
    {
        auto dateAt = pos(g_date);
        double dateW = g_date.DesiredSize().Width;
        dateH = g_date.DesiredSize().Height;
        g_dateMove.X(W / 2 - dateW / 2 - dateAt.X);
        g_dateMove.Y(top - dateAt.Y);
    }
    // Saat, tarihin hemen altında (rakamların üst boşluğu payı kadar yukarı)
    double clockTop = top + dateH - clockH * 0.12;
    g_clockMove.X(W / 2 - clockW / 2 - clockAt.X);
    g_clockMove.Y(clockTop - clockAt.Y);
}

static void Apply()
{
    auto content = Window::Current().Content();
    auto root = content.try_as<FrameworkElement>();
    if (!root) return;
    auto s = Settings();
    bool dirty = g_dirty.exchange(false);

    // Saat kaybolduysa (kilit ekranı yeniden kuruldu) ya da ayar değiştiyse baştan
    if (dirty || (g_clock && !VisualTreeHelper::GetParent(g_clock))) RestoreAll();

    if (!g_clock)
    {
        Find(root);
        if (!g_clock) return;
        double H = root.ActualHeight() > 0 ? root.ActualHeight() : 1080;
        double size = H * 0.125 * s.clockScale / 100.0;
        StyleText(g_clock, size, true);
        g_clockMove = TranslateTransform();
        g_clock.RenderTransform(g_clockMove);
        if (g_date)
        {
            StyleText(g_date, std::max(18.0, size * 0.21), false);
            g_dateMove = TranslateTransform();
            g_date.RenderTransform(g_dateMove);
        }
        if (s.hideExtras) HideByName(root, kExtraNames, std::size(kExtraNames), false);
        if (s.removeDim) HideByName(root, kDimNames, std::size(kDimNames), true);
        g_lastText.clear();
        Wh_Log(L"Kilit ekranı bulundu (saat: %s)", g_clock.Name().c_str());
    }

    // Yazı (dakika) ya da ekran boyutu değişince yeniden ortala
    std::wstring text = std::wstring(g_clock.Text().c_str()) + L"|" + (g_date ? std::wstring(g_date.Text().c_str()) : L"");
    if (text != g_lastText || root.ActualWidth() != g_lastW || root.ActualHeight() != g_lastH)
    {
        g_lastText = text;
        g_lastW = root.ActualWidth();
        g_lastH = root.ActualHeight();
        Position(root, s);
    }
}

// ---------------------------------------------------------------- İş parçacıkları
// Kilit ekranının arayüz iş parçacığında çalışır: XAML nesnelerine sadece burada dokunulur.
static LRESULT CALLBACK GetMsgProc(int code, WPARAM wParam, LPARAM lParam)
{
    if (code >= 0)
    {
        ULONGLONG now = GetTickCount64();
        if (g_dirty || now - g_lastTick > 1000)
        {
            g_lastTick = now;
            try { Apply(); }
            catch (winrt::hresult_error const& e) { Wh_Log(L"Hata: %s", e.message().c_str()); }
            catch (...) { Wh_Log(L"Hata (bilinmeyen)"); }
        }
    }
    return CallNextHookEx(nullptr, code, wParam, lParam);
}

static BOOL CALLBACK FindCoreWindow(HWND hwnd, LPARAM lParam)
{
    DWORD pid = 0;
    GetWindowThreadProcessId(hwnd, &pid);
    if (pid != GetCurrentProcessId()) return TRUE;
    wchar_t cls[64] = L"";
    GetClassNameW(hwnd, cls, 64);
    if (wcscmp(cls, L"Windows.UI.Core.CoreWindow") != 0) return TRUE;
    *reinterpret_cast<HWND*>(lParam) = hwnd;
    return FALSE;
}

static DWORD WINAPI Worker(void*)
{
    // Kilit ekranı penceresi oluşunca onun iş parçacığına bağlan
    while (!g_stop && !g_hook)
    {
        HWND found = nullptr;
        EnumWindows(FindCoreWindow, reinterpret_cast<LPARAM>(&found));
        if (found)
        {
            DWORD tid = GetWindowThreadProcessId(found, nullptr);
            g_hook = SetWindowsHookExW(WH_GETMESSAGE, GetMsgProc, nullptr, tid);
            if (g_hook) g_uiWnd = found;
            else Wh_Log(L"Kanca kurulamadı: %u", GetLastError());
        }
        if (!g_hook && WaitForSingleObject(g_stopEvent, 1000) == WAIT_OBJECT_0) return 0;
    }
    // Arayüz boştayken de saniyede bir uyandır (dakika değişince yeniden ortalansın)
    while (!g_stop)
    {
        if (g_uiWnd) PostMessageW(g_uiWnd, WM_NULL, 0, 0);
        if (WaitForSingleObject(g_stopEvent, 1000) == WAIT_OBJECT_0) break;
    }
    return 0;
}

// Bir işi pencerenin iş parçacığında çalıştırır ve bitmesini bekler (kapanışta geri yükleme için)
static UINT g_runMsg = 0;
using RunProc = void (*)();

static LRESULT CALLBACK RunHook(int code, WPARAM wParam, LPARAM lParam)
{
    if (code == HC_ACTION)
    {
        auto* cwp = reinterpret_cast<const CWPSTRUCT*>(lParam);
        if (cwp->message == g_runMsg) reinterpret_cast<RunProc>(cwp->lParam)();
    }
    return CallNextHookEx(nullptr, code, wParam, lParam);
}

static bool RunOnUiThread(HWND hwnd, RunProc proc)
{
    if (!g_runMsg) g_runMsg = RegisterWindowMessageW(L"MacStyleLockScreen_Run");
    DWORD tid = GetWindowThreadProcessId(hwnd, nullptr);
    if (!tid) return false;
    if (tid == GetCurrentThreadId()) { proc(); return true; }
    HHOOK h = SetWindowsHookExW(WH_CALLWNDPROC, RunHook, nullptr, tid);
    if (!h) return false;
    SendMessageW(hwnd, g_runMsg, 0, reinterpret_cast<LPARAM>(proc));
    UnhookWindowsHookEx(h);
    return true;
}

static void TeardownOnUiThread()
{
    if (g_hook) { UnhookWindowsHookEx(g_hook); g_hook = nullptr; }
    try { RestoreAll(); } catch (...) {}
}

// ---------------------------------------------------------------- Windhawk
BOOL Wh_ModInit()
{
    LoadSettings();
    g_stop = false;
    g_stopEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (!g_stopEvent) return FALSE;
    g_thread = CreateThread(nullptr, 0, Worker, nullptr, 0, nullptr);
    return g_thread != nullptr;
}

void Wh_ModUninit()
{
    g_stop = true;
    SetEvent(g_stopEvent);
    if (g_thread)
    {
        WaitForSingleObject(g_thread, INFINITE);
        CloseHandle(g_thread);
        g_thread = nullptr;
    }
    CloseHandle(g_stopEvent);
    g_stopEvent = nullptr;
    if (g_uiWnd)
    {
        if (!RunOnUiThread(g_uiWnd, TeardownOnUiThread)) Wh_Log(L"Geri yükleme arayüz iş parçacığında çalıştırılamadı");
        g_uiWnd = nullptr;
    }
}

void Wh_ModSettingsChanged()
{
    LoadSettings();
    g_dirty = true;
}
