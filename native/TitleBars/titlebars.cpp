// MacStyle — macOS tarzı pencere düğmeleri (trafik ışıkları) ve ortalanmış başlık.
//
// Bu DLL, MacStyle'ın kurduğu genel WH_CBT kancasıyla diğer uygulamaların süreçlerine yüklenir (pencere
// öne gelince tetiklenir; her mesajda değil). Açık pencereler için etkinleştirmede birkaç saniyeliğine
// WH_GETMESSAGE kancası da kurulur. 32 bit uygulamalar için aynı kaynak 32 bit derlenir (MacStyleTitleBars32).
// Uygun her üst düzey pencerede:
//   • Windows'un küçült/büyüt/kapat düğmeleri gizlenir (WS_SYSMENU kaldırılır), başlık yazısı ve simgesi
//     çizilmez (WTNCA_NODRAWCAPTION | WTNCA_NODRAWICON),
//   • pencereye ait (owned) iki küçük katmanlı pencere eklenir: solda tıklanabilir trafik ışıkları,
//     ortada fareyi geçiren başlık yazısı. İkisi de pencerenin kendi iş parçacığında yaşar; pencere
//     hareket ettikçe aynı anda (WM_WINDOWPOSCHANGED) yerleştirilir, gecikme olmaz.
//
// Güvenlik:
//   • Oyunlara, anti-cheat'li süreçlere, tarayıcılara ve kendi başlık çubuğunu çizen uygulamalara
//     hiç yüklenmez (DllMain FALSE döner → Windows DLL'i o sürece yüklemez).
//   • Yüklendiği süreçte sabitlenir (pin): kanca kaldırılsa da alt sınıflama yordamı bellekte kalır, çökme olmaz.
//   • MacStyle kapanınca/çökünce ("Alive" olayı kaybolunca) pencereler eski haline döner.
//
// Derleme: native/TitleBars/build.sh (MinGW) — çıktı MacStyle/Native/MacStyleTitleBars.dll

#ifndef UNICODE
#define UNICODE
#endif
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <commctrl.h>
#include <uxtheme.h>
#include <dwmapi.h>
#include <algorithm>
#include <cwchar>
#include <cwctype>
#include <cstdarg>
#include <cstdio>
#include <gdiplus.h>

using namespace Gdiplus;

namespace {

HINSTANCE g_inst;
bool g_allowed;                 // bu süreçte çalışabilir mi
bool g_explorer;                // explorer.exe: sadece Dosya Gezgini pencerelerine dokun
float g_coverDip = 138;         // Chromium/Electron: uygulamanın kendi düğmelerinin genişliği (3 × 46 DIP)
UINT g_msgAttach, g_msgDetach;  // MacStyle'ın tüm pencerelere gönderdiği mesajlar
const UINT_PTR SubclassId = 0x4D435442; // 'MCTB'
// Sürüm numaralı: aynı uygulamada eski sürüm DLL hâlâ yüklüyse (farklı yapı) onun pencerelerine dokunulmaz
const wchar_t PropBar[] = L"MacStyle.TitleBar.4";
const wchar_t* const OldProps[] = {L"MacStyle.TitleBar", L"MacStyle.TitleBar.2", L"MacStyle.TitleBar.3"};
const wchar_t PropSkip[] = L"MacStyle.TitleBar.Skip";
const wchar_t AliveEvent[] = L"Local\\MacStyle.TitleBars.Alive";
const wchar_t LightsClass[] = L"MacStyle.TitleBars.Lights";
const wchar_t TitleClass[] = L"MacStyle.TitleBars.Title";
const wchar_t PatchClass[] = L"MacStyle.TitleBars.Patch";
const float ExtraHeight = 7;    // Mac başlık çubuğu Windows'unkinden biraz yüksek (DIP)

ULONG_PTR g_gdiplus;
bool g_classes;
wchar_t g_exe[MAX_PATH];

// Tanı kaydı: %LOCALAPPDATA%\MacStyle\titlebars.log (hangi pencere neden atlandı). 256 KB'ı geçince yazmaz.
void Log(const wchar_t* fmt, ...)
{
    wchar_t dir[MAX_PATH];
    if (!GetEnvironmentVariableW(L"LOCALAPPDATA", dir, MAX_PATH)) return;
    wchar_t path[MAX_PATH + 40];
    swprintf(path, MAX_PATH + 40, L"%ls\\MacStyle\\titlebars.log", dir);
    HANDLE f = CreateFileW(path, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, 0, nullptr);
    if (f == INVALID_HANDLE_VALUE) return;
    LARGE_INTEGER size{};
    if (GetFileSizeEx(f, &size) && size.QuadPart < 256 * 1024)
    {
        wchar_t msg[600];
        va_list a;
        va_start(a, fmt);
        vswprintf(msg, 600, fmt, a);
        va_end(a);
        SYSTEMTIME t;
        GetLocalTime(&t);
        wchar_t line[900];
        int n = swprintf(line, 900, L"%02d:%02d:%02d %ls [%lu] %ls\r\n", t.wHour, t.wMinute, t.wSecond, g_exe, GetCurrentProcessId(), msg);
        if (n > 0)
        {
            char utf8[2800]; // Türkçe karakterler için UTF-8
            int un = WideCharToMultiByte(CP_UTF8, 0, line, n, utf8, sizeof(utf8), nullptr, nullptr);
            DWORD written;
            if (un > 0) WriteFile(f, utf8, (DWORD)un, &written, nullptr);
        }
    }
    CloseHandle(f);
}

// Bir pencerenin trafik ışığı durumu
struct Bar
{
    HWND target = nullptr, lights = nullptr, title = nullptr;
    LONG_PTR removedStyle = 0;  // kaldırdığımız stil bitleri (geri eklemek için)
    bool active = true, hover = false;
    int pressed = -1;           // basılı düğme (0 kapat, 1 küçült, 2 büyüt)
    float scale = 1;
    RECT frame{};               // görünen pencere çerçevesi (ekran pikseli)
    int caption = 0;            // başlık çubuğu yüksekliği (piksel)
    int drawnW = 0, drawnH = 0; // son çizildiği boyut: sadece taşındıysa yeniden çizilmez
    float drawnScale = 0;
    bool drawnZoomed = false;
    bool rounded = false;       // Windows 10: pencereye yuvarlak köşeli bölge verildi
    bool covered = false;       // başlığı uygulama kendisi çiziyor (Win10 Dosya Gezgini): standart yükseklikte bant örtülür
    int regionW = 0, regionH = 0;
    // Kendi başlığını çizen Chromium/Electron uygulaması (Chrome, Edge, VS Code, Discord...):
    // uygulamanın üst satırının solunda Mac düğmeleri, sağdaki kendi düğmelerinin üstünde aynı renkte şerit
    bool custom = false;
    bool frameHost = false;     // Store uygulaması çerçevesi: satırın tamamı örtülür, başlık ortada çizilir
    bool measured = false;      // satır yüksekliği ölçüldü (sonra sadece boyut değişince yeniden ölçülür)
    HWND left = nullptr, right = nullptr;
    COLORREF barColor = RGB(240, 240, 240);
    bool barDark = false;
};

// Windows 11 köşeleri kendisi yuvarlatır; Windows 10'da biz yuvarlatırız
bool IsWindows11()
{
    static int cached = -1;
    if (cached < 0)
    {
        typedef LONG(WINAPI * RtlGetVersionFn)(OSVERSIONINFOW*);
        OSVERSIONINFOW v{};
        v.dwOSVersionInfoSize = sizeof(v);
        auto fn = reinterpret_cast<RtlGetVersionFn>(reinterpret_cast<void*>(GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "RtlGetVersion")));
        cached = fn && fn(&v) == 0 && v.dwBuildNumber >= 22000 ? 1 : 0;
    }
    return cached == 1;
}

// Windows 10: görünen çerçeve, pencere dikdörtgeninin içinde (sol/sağ/alt kenarlarda görünmez boyutlandırma payı)
int InvisibleBorder(HWND h)
{
    UINT dpi = GetDpiForWindow(h);
    if (!dpi) dpi = 96;
    return GetSystemMetricsForDpi(SM_CXSIZEFRAME, dpi) + GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpi) - 1;
}

// ---------------------------------------------------------------- Hangi süreçler

bool ContainsI(const wchar_t* hay, const wchar_t* needle)
{
    size_t n = wcslen(needle);
    for (const wchar_t* p = hay; *p; ++p)
        if (_wcsnicmp(p, needle, n) == 0) return true;
    return false;
}

// Oyunlar ve anti-cheat: DLL'in bu süreçlere hiç yüklenmemesi gerekir.
bool IsExcludedProcess()
{
    wchar_t path[MAX_PATH * 2] = {};
    if (!GetModuleFileNameW(nullptr, path, MAX_PATH * 2)) return true;
    const wchar_t* exe = wcsrchr(path, L'\\');
    exe = exe ? exe + 1 : path;

    // Oyun mağazalarının kurulum klasörleri
    static const wchar_t* dirs[] = {
        L"\\steamapps\\", L"\\Epic Games\\", L"\\Riot Games\\", L"\\XboxGames\\", L"\\EA Games\\",
        L"\\Electronic Arts\\", L"\\Ubisoft\\", L"\\Battle.net\\", L"\\Blizzard\\", L"\\GOG Galaxy\\",
        L"\\Rockstar Games\\", L"\\FACEIT\\", L"\\EasyAntiCheat", L"\\BattlEye\\", L"\\WindowsApps\\",
    };
    for (auto d : dirs) if (ContainsI(path, d)) return true;

    // Kendi başlık çubuğunu çizen ya da dokunulmaması gereken programlar
    static const wchar_t* exes[] = {
        L"MacStyle.exe", L"MacStyleTitleBars32.exe", L"dwm.exe", L"csrss.exe", L"winlogon.exe", L"LogonUI.exe",
        L"ShellExperienceHost.exe", L"StartMenuExperienceHost.exe", L"SearchHost.exe", L"SearchApp.exe",
        L"TextInputHost.exe", L"SystemSettings.exe", L"LockApp.exe",
        L"msedgewebview2.exe", L"firefox.exe", L"WhatsApp.exe", L"Telegram.exe", L"steam.exe", L"steamwebhelper.exe",
        L"EpicGamesLauncher.exe", L"RiotClientServices.exe", L"RiotClientUx.exe", L"LeagueClient.exe",
        L"LeagueClientUx.exe", L"vgc.exe", L"vgtray.exe", L"EADesktop.exe", L"Battle.net.exe",
        L"FACEIT.exe", L"faceitclient.exe", L"WINWORD.EXE", L"EXCEL.EXE", L"POWERPNT.EXE",
        L"OUTLOOK.EXE", L"ONENOTE.EXE", L"WindowsTerminal.exe",
    };
    for (auto e : exes) if (_wcsicmp(exe, e) == 0) return true;

    // Oyun motoru / oyun kütüphanesi / anti-cheat yüklü süreç = oyun
    static const wchar_t* modules[] = {
        // (d3d12/vulkan değil: Dosya Gezgini ve birçok normal uygulama da yükler)
        L"xinput1_3.dll", L"xinput1_4.dll", L"xinput9_1_0.dll",
        L"steam_api64.dll", L"EOSSDK-Win64-Shipping.dll", L"EasyAntiCheat_x64.dll", L"EasyAntiCheat_EOS.dll",
        L"BEClient_x64.dll", L"GameOverlayRenderer64.dll", L"UnityPlayer.dll", L"d3dx9_43.dll",
        L"GFSDK_Aftermath_Lib.x64.dll", L"nvngx_dlss.dll",
    };
    for (auto m : modules) if (GetModuleHandleW(m)) return true;
    return false;
}

// ---------------------------------------------------------------- Ölçüler

bool Measure(Bar* b)
{
    HWND h = b->target;
    UINT dpi = GetDpiForWindow(h);
    b->scale = (dpi ? dpi : 96) / 96.0f;
    if (b->custom)
    {
        // Chromium/Electron'da istemci alanı = pencerenin görünen kısmı (DWM sınırları bazen görünmez kenarı da içerir)
        RECT cr;
        GetClientRect(h, &cr);
        POINT c{0, 0};
        if (!ClientToScreen(h, &c)) return false;
        b->frame = RECT{c.x, c.y, c.x + cr.right, c.y + cr.bottom};
        return b->caption > 0;
    }
    if (b->rounded)
    {
        // Bölge verilince DWM çerçeve sınırlarını artık doğru vermez: kenar payından hesapla
        RECT wr;
        GetWindowRect(h, &wr);
        int in = InvisibleBorder(h);
        b->frame = RECT{wr.left + in, wr.top, wr.right - in, wr.bottom - in};
    }
    else if (FAILED(DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, &b->frame, sizeof(RECT))))
        GetWindowRect(h, &b->frame);
    if (b->covered)
    {
        UINT d = dpi ? dpi : 96;
        int cap = GetSystemMetricsForDpi(SM_CYCAPTION, d);
        if (!IsZoomed(h)) cap += GetSystemMetricsForDpi(SM_CYSIZEFRAME, d) + GetSystemMetricsForDpi(SM_CXPADDEDBORDER, d);
        b->caption = cap;
        return true;
    }
    // Başlık çubuğunun altı: menüsü olan pencerede menünün üstü (menü örtülmesin), yoksa istemci alanının üstü
    int bottom;
    MENUBARINFO mbi{};
    mbi.cbSize = sizeof(mbi);
    if (GetMenu(h) && GetMenuBarInfo(h, OBJID_MENU, 0, &mbi) && mbi.rcBar.bottom > mbi.rcBar.top)
        bottom = mbi.rcBar.top;
    else
    {
        POINT client{0, 0};
        if (!ClientToScreen(h, &client)) return false;
        bottom = client.y;
    }
    b->caption = bottom - b->frame.top;
    return b->caption > 0;
}

// Pencere köşesi yarıçapı (piksel): Windows 11'in kendi köşesi 8, Windows 10'da macOS gibi 10
float CornerRadius(const Bar* b)
{
    if (IsZoomed(b->target)) return 0;
    if (IsWindows11()) return 8 * b->scale;
    return b->rounded ? 10 * b->scale : 0;
}

// Windows 10: pencereye yuvarlak köşeli bölge ver (büyütülmüşken kaldır). Bölge verilince gölge kaybolur.
void UpdateRegion(Bar* b)
{
    if (IsWindows11()) return;
    HWND h = b->target;
    bool want = !IsZoomed(h) && (GetWindowLongPtrW(h, GWL_STYLE) & WS_THICKFRAME);
    RECT wr;
    GetWindowRect(h, &wr);
    int w = wr.right - wr.left, ht = wr.bottom - wr.top;
    if (!want)
    {
        if (b->rounded) { b->rounded = false; b->regionW = b->regionH = 0; SetWindowRgn(h, nullptr, TRUE); }
        return;
    }
    if (b->rounded && w == b->regionW && ht == b->regionH) return;
    UINT dpi = GetDpiForWindow(h);
    int in = InvisibleBorder(h), d = (int)(20 * (dpi ? dpi : 96) / 96.0f);
    HRGN rgn = CreateRoundRectRgn(in, 0, w - in + 1, ht - in + 1, d, d);
    if (!rgn) return;
    // Önce kaydet: SetWindowRgn pencere konum mesajı gönderir ve buraya tekrar girilir
    b->rounded = true; b->regionW = w; b->regionH = ht;
    if (!SetWindowRgn(h, rgn, TRUE)) { DeleteObject(rgn); b->rounded = false; b->regionW = b->regionH = 0; }
}

// Standart başlık çubuğu yüksekliği (bu DPI'da); kendi başlığını çizen uygulamaları ayırt etmek için
int ExpectedCaption(HWND h)
{
    UINT dpi = GetDpiForWindow(h);
    if (!dpi) dpi = 96;
    return GetSystemMetricsForDpi(SM_CYCAPTION, dpi);
}

bool IsDarkCaption(HWND h)
{
    BOOL dark = FALSE;
    if (SUCCEEDED(DwmGetWindowAttribute(h, 20 /*DWMWA_USE_IMMERSIVE_DARK_MODE*/, &dark, sizeof(dark)))) return dark != FALSE;
    if (SUCCEEDED(DwmGetWindowAttribute(h, 19 /*Win10 1809-1909*/, &dark, sizeof(dark)))) return dark != FALSE;
    return false;
}

// ---------------------------------------------------------------- Çizim

// 32 bit önceden çarpılmış alfalı bitmap üzerinde çizip katmanlı pencereyi günceller
template <typename Paint>
void Present(HWND wnd, int x, int y, int w, int h, Paint paint)
{
    if (w <= 0 || h <= 0) return;
    BITMAPINFO bi{};
    bi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bi.bmiHeader.biWidth = w;
    bi.bmiHeader.biHeight = -h;
    bi.bmiHeader.biPlanes = 1;
    bi.bmiHeader.biBitCount = 32;
    void* bits = nullptr;
    HDC screen = GetDC(nullptr);
    HDC mem = CreateCompatibleDC(screen);
    HBITMAP dib = CreateDIBSection(screen, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (!dib || !mem) { if (dib) DeleteObject(dib); if (mem) DeleteDC(mem); ReleaseDC(nullptr, screen); return; }
    HGDIOBJ old = SelectObject(mem, dib);
    {
        Bitmap canvas(w, h, w * 4, PixelFormat32bppPARGB, static_cast<BYTE*>(bits));
        Graphics g(&canvas);
        g.Clear(Color(0, 0, 0, 0));
        g.SetSmoothingMode(SmoothingModeAntiAlias);
        g.SetPixelOffsetMode(PixelOffsetModeHalf);
        paint(g);
    }
    POINT dst{x, y}, src{0, 0};
    SIZE size{w, h};
    BLENDFUNCTION blend{AC_SRC_OVER, 0, 255, AC_SRC_ALPHA};
    UpdateLayeredWindow(wnd, screen, &dst, &size, mem, &src, 0, &blend, ULW_ALPHA);
    SelectObject(mem, old);
    DeleteObject(dib);
    DeleteDC(mem);
    ReleaseDC(nullptr, screen);
}

const float Diameter = 12, Gap = 8, LeftMargin = 12;

// Trafik ışıkları penceresinin boyu (genişlik)
int LightsWidth(const Bar* b) { return (int)((LeftMargin + 3 * Diameter + 2 * Gap + 6) * b->scale); }

int HitLight(const Bar* b, int x)
{
    float s = b->scale;
    for (int i = 0; i < 3; ++i)
    {
        float left = (LeftMargin + i * (Diameter + Gap) - Gap / 2) * s;
        if (x >= left && x < left + (Diameter + Gap) * s) return i;
    }
    return -1;
}

bool ButtonEnabled(const Bar* b, int i)
{
    LONG_PTR style = GetWindowLongPtrW(b->target, GWL_STYLE);
    if (i == 1) return (style & WS_MINIMIZEBOX) != 0;
    if (i == 2) return (style & WS_MAXIMIZEBOX) != 0;
    return true;
}

void RenderLights(Bar* b)
{
    if (!b->lights) return;
    int w = LightsWidth(b), h = b->caption;
    float s = b->scale, d = Diameter * s;
    bool dark = b->custom ? b->barDark : IsDarkCaption(b->target);
    Present(b->lights, b->frame.left, b->frame.top, w, h, [&](Graphics& g)
    {
        // macOS renkleri: kapat, küçült, büyüt
        static const Color fills[3] = {Color(255, 0xFF, 0x5F, 0x57), Color(255, 0xFE, 0xBC, 0x2E), Color(255, 0x28, 0xC8, 0x40)};
        static const Color rims[3] = {Color(255, 0xE2, 0x46, 0x3F), Color(255, 0xE1, 0xA1, 0x16), Color(255, 0x1A, 0xAB, 0x29)};
        static const Color glyphs[3] = {Color(230, 0x4D, 0x00, 0x00), Color(230, 0x98, 0x57, 0x12), Color(230, 0x00, 0x65, 0x00)};
        Color idle = dark ? Color(255, 0x5A, 0x5A, 0x5F) : Color(255, 0xD0, 0xD0, 0xD3);
        Color idleRim = dark ? Color(255, 0x4A, 0x4A, 0x4F) : Color(255, 0xB8, 0xB8, 0xBC);
        float cy = h / 2.0f;
        for (int i = 0; i < 3; ++i)
        {
            float x = (LeftMargin + i * (Diameter + Gap)) * s;
            bool enabled = ButtonEnabled(b, i);
            bool colored = enabled && (b->active || b->hover);
            Color fill = colored ? fills[i] : idle, rim = colored ? rims[i] : idleRim;
            if (colored && b->pressed == i)
                fill = Color(255, (BYTE)(fill.GetR() * 0.8), (BYTE)(fill.GetG() * 0.8), (BYTE)(fill.GetB() * 0.8));
            SolidBrush br(fill);
            g.FillEllipse(&br, x, cy - d / 2, d, d);
            Pen rp(rim, 0.6f * s);
            g.DrawEllipse(&rp, x + 0.3f * s, cy - d / 2 + 0.3f * s, d - 0.6f * s, d - 0.6f * s);
            if (!(b->hover && enabled)) continue;

            // Üzerine gelince işaretler: ×, −, büyüt (iki üçgen)
            float cx = x + d / 2, r = d * 0.24f;
            Pen gp(glyphs[i], 1.1f * s);
            gp.SetStartCap(LineCapRound);
            gp.SetEndCap(LineCapRound);
            if (i == 0)
            {
                g.DrawLine(&gp, cx - r, cy - r, cx + r, cy + r);
                g.DrawLine(&gp, cx - r, cy + r, cx + r, cy - r);
            }
            else if (i == 1)
                g.DrawLine(&gp, cx - r * 1.25f, cy, cx + r * 1.25f, cy);
            else
            {
                SolidBrush gb(glyphs[i]);
                float a = d * 0.29f;
                PointF t1[3] = {PointF(cx - a, cy - a + 0.2f * s), PointF(cx + a * 0.45f, cy - a + 0.2f * s), PointF(cx - a, cy + a * 0.45f)};
                PointF t2[3] = {PointF(cx + a, cy + a - 0.2f * s), PointF(cx - a * 0.45f, cy + a - 0.2f * s), PointF(cx + a, cy - a * 0.45f)};
                g.FillPolygon(&gb, t1, 3);
                g.FillPolygon(&gb, t2, 3);
            }
        }
    });
}

// Başlık çubuğu yüzeyi: macOS gri zemin (açık/koyu), alt ayırıcı çizgi, ortada başlık. Fareyi geçirir.
void RenderTitle(Bar* b)
{
    if (!b->title) return;
    int w = b->frame.right - b->frame.left, h = b->caption;
    if (w < 60) { ShowWindow(b->title, SW_HIDE); return; }
    wchar_t text[512] = {};
    GetWindowTextW(b->target, text, 512);
    bool dark = IsDarkCaption(b->target);
    float s = b->scale, r = CornerRadius(b);
    int lw = LightsWidth(b);
    Present(b->title, b->frame.left, b->frame.top, w, h, [&](Graphics& g)
    {
        // Zemin: üstü yuvarlak köşeli
        GraphicsPath path;
        if (r > 0)
        {
            path.AddArc(0.0f, 0.0f, 2 * r, 2 * r, 180, 90);
            path.AddArc(w - 2 * r, 0.0f, 2 * r, 2 * r, 270, 90);
            path.AddLine((REAL)w, r, (REAL)w, (REAL)h);
            path.AddLine((REAL)w, (REAL)h, 0.0f, (REAL)h);
            path.CloseFigure();
        }
        else path.AddRectangle(RectF(0, 0, (REAL)w, (REAL)h));
        Color top, bottom, line;
        if (dark)
        {
            top = b->active ? Color(255, 0x3B, 0x3B, 0x3E) : Color(255, 0x2E, 0x2E, 0x31);
            bottom = b->active ? Color(255, 0x32, 0x32, 0x35) : Color(255, 0x2E, 0x2E, 0x31);
            line = Color(255, 0x1A, 0x1A, 0x1C);
        }
        else
        {
            top = b->active ? Color(255, 0xF5, 0xF5, 0xF7) : Color(255, 0xF6, 0xF6, 0xF6);
            bottom = b->active ? Color(255, 0xE6, 0xE6, 0xE9) : Color(255, 0xF6, 0xF6, 0xF6);
            line = b->active ? Color(255, 0xCB, 0xCB, 0xCE) : Color(255, 0xDD, 0xDD, 0xDF);
        }
        LinearGradientBrush fill(PointF(0, 0), PointF(0, (REAL)h + 1), top, bottom);
        g.FillPath(&fill, &path);
        // Üst kenarda ince parlak çizgi, altta ayırıcı
        Pen shine(dark ? Color(40, 255, 255, 255) : Color(170, 255, 255, 255), 1.0f);
        g.DrawLine(&shine, r, 0.5f, w - r, 0.5f);
        SolidBrush sep(line);
        g.FillRectangle(&sep, 0.0f, h - std::max(1.0f, s), (REAL)w, std::max(1.0f, s));

        // Başlık (pencere ortasında; ışıklarla çakışmasın)
        g.SetTextRenderingHint(TextRenderingHintAntiAliasGridFit);
        BYTE alpha = b->active ? 225 : 120;
        SolidBrush br(dark ? Color(alpha, 255, 255, 255) : Color(alpha, 0x1D, 0x1D, 0x1F));
        Font semibold(L"Segoe UI Semibold", 12.0f * s, FontStyleRegular, UnitPixel);
        Font bold(L"Segoe UI", 12.0f * s, FontStyleBold, UnitPixel);
        Font* font = semibold.GetLastStatus() == Ok ? &semibold : &bold;
        StringFormat fmt;
        fmt.SetAlignment(StringAlignmentCenter);
        fmt.SetLineAlignment(StringAlignmentCenter);
        fmt.SetTrimming(StringTrimmingEllipsisCharacter);
        fmt.SetFormatFlags(StringFormatFlagsNoWrap);
        RectF area((REAL)lw, 0, (REAL)std::max(0, w - 2 * lw), (REAL)h - s);
        g.DrawString(text, -1, font, area, &fmt, &br);
    });
    ShowWindow(b->title, SW_SHOWNOACTIVATE);
    // Işıklar başlık yüzeyinin hemen üstünde kalsın (başka pencerelerin üstüne çıkmadan)
    SetWindowPos(b->title, b->lights, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
}

// ---------------------------------------------------------------- Kendi başlığını çizen uygulamalar

// Ekrandan dikey bir piksel sütunu okur (BitBlt ile tek seferde; GetPixel'den çok hızlı)
bool ReadColumn(int x, int y, int n, COLORREF* out)
{
    BITMAPINFO bi{};
    bi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bi.bmiHeader.biWidth = 1;
    bi.bmiHeader.biHeight = -n;
    bi.bmiHeader.biPlanes = 1;
    bi.bmiHeader.biBitCount = 32;
    void* bits = nullptr;
    HDC screen = GetDC(nullptr);
    HDC mem = CreateCompatibleDC(screen);
    HBITMAP dib = CreateDIBSection(screen, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
    bool ok = false;
    if (mem && dib)
    {
        HGDIOBJ old = SelectObject(mem, dib);
        ok = BitBlt(mem, 0, 0, 1, n, screen, x, y, SRCCOPY) != FALSE;
        SelectObject(mem, old);
        if (ok)
            for (int i = 0; i < n; ++i)
            {
                DWORD p = static_cast<DWORD*>(bits)[i];
                out[i] = RGB((p >> 16) & 0xFF, (p >> 8) & 0xFF, p & 0xFF);
            }
    }
    if (dib) DeleteObject(dib);
    if (mem) DeleteDC(mem);
    ReleaseDC(nullptr, screen);
    return ok;
}

int ColorDiff(COLORREF a, COLORREF b)
{
    return abs(GetRValue(a) - GetRValue(b)) + abs(GetGValue(a) - GetGValue(b)) + abs(GetBValue(a) - GetBValue(b));
}

// Uygulamanın üst satırının rengini ve yüksekliğini ekrandan okur: kendi düğmelerinin hemen solundaki boş
// şeritte aşağı doğru ilk renk değişimi (Chrome'da araç çubuğu, VS Code'da düzenleyici) satırın sonudur.
void SampleBar(Bar* b, bool height = true)
{
    if (GetForegroundWindow() != b->target) return; // başka pencere üstteyse onun rengi okunurdu
    float s = b->scale;
    const int n = std::min(160, (int)(90 * s));
    // Birkaç sütun: biri simgeye (VS Code'un düzen düğmeleri, Chrome'un sekmesi) denk gelse de diğerleri doğru ölçer
    int edges[5], count = 0;
    COLORREF colors[5];
    for (int k = 0; k < 5; ++k)
    {
        int x = b->frame.right - (int)((g_coverDip + 8 + k * 23) * s);
        if (x <= b->frame.left + (int)(90 * s)) break;
        COLORREF col[160];
        if (!ReadColumn(x, b->frame.top, n, col)) continue;
        COLORREF base = col[(int)(3 * s)];
        int edge = 0;
        for (int i = (int)(4 * s); i + 1 < n; ++i)
            if (ColorDiff(col[i], base) > 18 && ColorDiff(col[i + 1], base) > 18) { edge = i; break; }
        if (edge >= (int)(24 * s) && edge <= (int)(70 * s)) { edges[count] = edge; colors[count] = base; ++count; }
    }
    if (count == 0) return;
    b->barColor = colors[0];
    COLORREF base = b->barColor;
    b->barDark = (GetRValue(base) * 299 + GetGValue(base) * 587 + GetBValue(base) * 114) / 1000 < 128;
    if (!height && b->measured) return;
    // En sık görülen (en küçük farkla aynı) yükseklik: ortanca
    for (int i = 1; i < count; ++i) // küçük dizi: basit sıralama
        for (int j = i; j > 0 && edges[j - 1] > edges[j]; --j) std::swap(edges[j - 1], edges[j]);
    b->caption = edges[count / 2];
    b->measured = true;
}

// Sol (ışıkların zemini) ve sağ (uygulamanın kendi düğmelerini örten) şeritler: satırın rengiyle düz
void RenderPatches(Bar* b)
{
    if (!b->left || !b->right) return;
    float s = b->scale, r = IsZoomed(b->target) || !IsWindows11() ? 0.0f : 8 * s;
    int h = b->caption, lw = LightsWidth(b), rw = (int)(g_coverDip * s) + 2;
    Color c(255, GetRValue(b->barColor), GetGValue(b->barColor), GetBValue(b->barColor));
    auto paint = [&](bool leftSide, int w)
    {
        return [&, leftSide, w](Graphics& g)
        {
            SolidBrush br(c);
            GraphicsPath path;
            if (r > 0)
            {
                if (leftSide)
                {
                    path.AddArc(0.0f, 0.0f, 2 * r, 2 * r, 180, 90);
                    path.AddLine(r, 0.0f, (REAL)w, 0.0f);
                    path.AddLine((REAL)w, 0.0f, (REAL)w, (REAL)h);
                    path.AddLine((REAL)w, (REAL)h, 0.0f, (REAL)h);
                }
                else
                {
                    path.AddLine(0.0f, 0.0f, w - r, 0.0f);
                    path.AddArc(w - 2 * r, 0.0f, 2 * r, 2 * r, 270, 90);
                    path.AddLine((REAL)w, r, (REAL)w, (REAL)h);
                    path.AddLine((REAL)w, (REAL)h, 0.0f, (REAL)h);
                }
                path.CloseFigure();
            }
            else path.AddRectangle(RectF(0, 0, (REAL)w, (REAL)h));
            g.SetSmoothingMode(SmoothingModeAntiAlias);
            g.FillPath(&br, &path);
        };
    };
    if (b->frameHost)
    {
        // Store uygulaması: satırın tamamı Mac zemini, başlık ortada (uygulamanın sola yaslı başlığı örtülür)
        int fw = b->frame.right - b->frame.left - rw;
        if (fw < lw) fw = lw;
        wchar_t text[256] = {};
        GetWindowTextW(b->target, text, 256);
        int full = b->frame.right - b->frame.left;
        auto bg = paint(true, fw);
        Present(b->left, b->frame.left, b->frame.top, fw, h, [&](Graphics& g)
        {
            bg(g);
            g.SetTextRenderingHint(TextRenderingHintAntiAliasGridFit);
            BYTE alpha = b->active ? 225 : 120;
            SolidBrush tb(b->barDark ? Color(alpha, 255, 255, 255) : Color(alpha, 0x1D, 0x1D, 0x1F));
            Font semibold(L"Segoe UI Semibold", 12.0f * s, FontStyleRegular, UnitPixel);
            Font bold(L"Segoe UI", 12.0f * s, FontStyleBold, UnitPixel);
            Font* font = semibold.GetLastStatus() == Ok ? &semibold : &bold;
            StringFormat fmt;
            fmt.SetAlignment(StringAlignmentCenter);
            fmt.SetLineAlignment(StringAlignmentCenter);
            fmt.SetTrimming(StringTrimmingEllipsisCharacter);
            fmt.SetFormatFlags(StringFormatFlagsNoWrap);
            RectF area((REAL)lw, 0, (REAL)std::max(0, full - 2 * lw), (REAL)h);
            g.DrawString(text, -1, font, area, &fmt, &tb);
        });
    }
    else Present(b->left, b->frame.left, b->frame.top, lw, h, paint(true, lw));
    Present(b->right, b->frame.right - rw, b->frame.top, rw, h, paint(false, rw));
    ShowWindow(b->left, SW_SHOWNOACTIVATE);
    ShowWindow(b->right, SW_SHOWNOACTIVATE);
    // Işıklar şeritlerin üstünde
    SetWindowPos(b->left, b->lights, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    SetWindowPos(b->right, b->lights, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
}

// Tam ekran (F11, video): pencere ekranın tamamını kaplıyor
bool IsFullscreen(HWND h)
{
    RECT wr;
    GetWindowRect(h, &wr);
    MONITORINFO mi{};
    mi.cbSize = sizeof(mi);
    if (!GetMonitorInfoW(MonitorFromWindow(h, MONITOR_DEFAULTTONEAREST), &mi)) return false;
    return wr.left <= mi.rcMonitor.left && wr.top <= mi.rcMonitor.top && wr.right >= mi.rcMonitor.right && wr.bottom >= mi.rcMonitor.bottom;
}

const UINT_PTR SampleTimer = 0x4D43; // pencere etkinleşince/boyut değişince satır rengi biraz sonra (uygulama çizdikten sonra) okunur

void PlaceCustom(Bar* b, bool resample)
{
    HWND h = b->target;
    if (!IsWindowVisible(h) || IsIconic(h) || IsFullscreen(h) || !Measure(b))
    {
        ShowWindow(b->lights, SW_HIDE);
        ShowWindow(b->left, SW_HIDE);
        ShowWindow(b->right, SW_HIDE);
        return;
    }
    if (resample) SetTimer(h, SampleTimer, 150, nullptr);
    RenderLights(b);
    ShowWindow(b->lights, SW_SHOWNOACTIVATE);
    RenderPatches(b);
}

void Place(Bar* b, bool redraw = false)
{
    if (b->custom) { PlaceCustom(b, redraw); return; }
    HWND h = b->target;
    if (IsWindowVisible(h) && !IsIconic(h)) UpdateRegion(b);
    bool show = IsWindowVisible(h) && !IsIconic(h) && Measure(b) && b->caption >= ExpectedCaption(h) * 0.6;
    if (!show)
    {
        ShowWindow(b->lights, SW_HIDE);
        ShowWindow(b->title, SW_HIDE);
        b->drawnW = 0;
        return;
    }
    int w = b->frame.right - b->frame.left;
    bool zoomed = IsZoomed(h) != FALSE;
    if (!redraw && w == b->drawnW && b->caption == b->drawnH && b->scale == b->drawnScale && zoomed == b->drawnZoomed && IsWindowVisible(b->lights))
    {
        // Sadece taşındı (sürükleme): yeniden çizmeden yerine koy
        const UINT f = SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER;
        SetWindowPos(b->lights, nullptr, b->frame.left, b->frame.top, 0, 0, f);
        if (IsWindowVisible(b->title)) SetWindowPos(b->title, nullptr, b->frame.left, b->frame.top, 0, 0, f);
        return;
    }
    b->drawnW = w; b->drawnH = b->caption; b->drawnScale = b->scale; b->drawnZoomed = zoomed;
    RenderLights(b);
    ShowWindow(b->lights, SW_SHOWNOACTIVATE);
    RenderTitle(b); // başlık yüzeyini ışıkların altına yerleştirir
}

// ---------------------------------------------------------------- Pencereler

void Detach(Bar* b);
BOOL CALLBACK DetachEach(HWND h, LPARAM);

LRESULT CALLBACK LightsProc(HWND w, UINT msg, WPARAM wp, LPARAM lp)
{
    auto* b = reinterpret_cast<Bar*>(GetWindowLongPtrW(w, GWLP_USERDATA));
    switch (msg)
    {
    case WM_MOUSEACTIVATE:
        return MA_NOACTIVATE; // tıklayınca odağı çalmasın
    case WM_MOUSEMOVE:
        if (b && !b->hover)
        {
            b->hover = true;
            TRACKMOUSEEVENT t{sizeof(t), TME_LEAVE, w, 0};
            TrackMouseEvent(&t);
            RenderLights(b);
        }
        return 0;
    case WM_MOUSELEAVE:
        if (b && GetCapture() != w) { b->hover = false; b->pressed = -1; RenderLights(b); }
        return 0;
    case WM_LBUTTONDOWN:
        if (b)
        {
            int i = HitLight(b, (short)LOWORD(lp));
            if (i >= 0 && ButtonEnabled(b, i)) { b->pressed = i; SetCapture(w); RenderLights(b); }
        }
        return 0;
    case WM_LBUTTONUP:
        if (b && b->pressed >= 0)
        {
            int i = b->pressed;
            b->pressed = -1;
            ReleaseCapture();
            POINT p{(short)LOWORD(lp), (short)HIWORD(lp)};
            RECT rc;
            GetClientRect(w, &rc);
            bool inside = PtInRect(&rc, p) && HitLight(b, p.x) == i;
            if (!inside) { b->hover = false; RenderLights(b); return 0; }
            HWND t = b->target;
            WPARAM cmd = i == 0 ? SC_CLOSE : i == 1 ? SC_MINIMIZE : (IsZoomed(t) ? SC_RESTORE : SC_MAXIMIZE);
            b->hover = false;
            RenderLights(b);
            PostMessageW(t, WM_SYSCOMMAND, cmd, 0);
        }
        return 0;
    case WM_NCDESTROY:
        SetWindowLongPtrW(w, GWLP_USERDATA, 0);
        break;
    }
    return DefWindowProcW(w, msg, wp, lp);
}

LRESULT CALLBACK RightPatchProc(HWND w, UINT msg, WPARAM wp, LPARAM lp)
{
    HWND owner = GetWindow(w, GW_OWNER);
    switch (msg)
    {
    case WM_MOUSEACTIVATE:
        return MA_NOACTIVATE;
    case WM_LBUTTONDOWN:
        // Mac'te burası boş başlık: sürükleyince pencere taşınır (gizlenen düğmelere tıklanmaz)
        if (owner)
        {
            SetForegroundWindow(owner);
            ReleaseCapture();
            PostMessageW(owner, WM_SYSCOMMAND, SC_MOVE | HTCAPTION, 0);
        }
        return 0;
    case WM_LBUTTONDBLCLK:
        if (owner) PostMessageW(owner, WM_SYSCOMMAND, IsZoomed(owner) ? SC_RESTORE : SC_MAXIMIZE, 0);
        return 0;
    case WM_RBUTTONUP:
        return 0;
    }
    return DefWindowProcW(w, msg, wp, lp);
}

void RegisterClasses()
{
    if (g_classes) return;
    WNDCLASSEXW wc{};
    wc.cbSize = sizeof(wc);
    wc.hInstance = g_inst;
    wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    wc.lpfnWndProc = LightsProc;
    wc.lpszClassName = LightsClass;
    RegisterClassExW(&wc);
    wc.lpfnWndProc = DefWindowProcW;
    wc.lpszClassName = TitleClass;
    RegisterClassExW(&wc);
    wc.style = CS_DBLCLKS;
    wc.lpfnWndProc = RightPatchProc;
    wc.lpszClassName = PatchClass;
    RegisterClassExW(&wc);
    g_classes = true;
}

bool MacStyleAlive()
{
    HANDLE e = OpenEventW(SYNCHRONIZE, FALSE, AliveEvent);
    if (!e) return false;
    CloseHandle(e);
    return true;
}

LRESULT CALLBACK TargetProc(HWND h, UINT msg, WPARAM wp, LPARAM lp, UINT_PTR, DWORD_PTR ref)
{
    auto* b = reinterpret_cast<Bar*>(ref);
    if (msg == g_msgDetach && g_msgDetach)
    {
        // MacStyle "geri al" dedi (ya da kapandı): bu iş parçacığının tüm pencereleri eski haline
        EnumThreadWindows(GetCurrentThreadId(), DetachEach, 0);
        return 0; // b artık silindi, dokunma
    }
    switch (msg)
    {
    case WM_NCDESTROY:
    {
        RemoveWindowSubclass(h, TargetProc, SubclassId);
        RemovePropW(h, PropBar);
        delete b; // sahipli pencereler (ışıklar, başlık) sahibiyle birlikte zaten yok edildi
        return DefSubclassProc(h, msg, wp, lp);
    }
    case WM_NCCALCSIZE:
    {
        LRESULT r = DefSubclassProc(h, msg, wp, lp);
        // Menüsüz pencerede başlık çubuğunu biraz uzat (istemci alanı aşağı kayar)
        if (wp && !GetMenu(h) && !b->covered && !b->custom)
        {
            UINT dpi = GetDpiForWindow(h);
            reinterpret_cast<NCCALCSIZE_PARAMS*>(lp)->rgrc[0].top += (LONG)(ExtraHeight * (dpi ? dpi : 96) / 96.0f);
        }
        return r;
    }
    case WM_NCHITTEST:
    {
        LRESULT r = DefSubclassProc(h, msg, wp, lp);
        // Uzattığımız bant da başlık sayılsın (sürükleme, çift tıklayınca büyütme)
        if (r == HTCLIENT || r == HTNOWHERE || r == HTBORDER || r == HTERROR)
        {
            POINT p{(short)LOWORD(lp), (short)HIWORD(lp)};
            if (!GetMenu(h) && !b->covered && !b->custom && p.y >= b->frame.top && p.y < b->frame.top + b->caption && p.x >= b->frame.left && p.x < b->frame.right)
                return HTCAPTION;
        }
        return r;
    }
    case WM_WINDOWPOSCHANGED:
    case WM_SIZE:
    case WM_DPICHANGED:
    case WM_SHOWWINDOW:
    {
        LRESULT r = DefSubclassProc(h, msg, wp, lp);
        if (msg == WM_SHOWWINDOW && !wp)
        {
            ShowWindow(b->lights, SW_HIDE);
            if (b->title) ShowWindow(b->title, SW_HIDE);
            if (b->left) { ShowWindow(b->left, SW_HIDE); ShowWindow(b->right, SW_HIDE); }
        }
        else
        {
            bool resized = b->custom && (msg == WM_SIZE || msg == WM_DPICHANGED);
            if (resized) b->measured = false;
            Place(b, resized);
        }
        return r;
    }
    case WM_NCACTIVATE:
    {
        b->active = wp != FALSE;
        LRESULT r = DefSubclassProc(h, msg, wp, lp);
        if (b->custom) { if (IsWindowVisible(b->lights)) { RenderLights(b); if (b->active) SetTimer(h, SampleTimer, 150, nullptr); } }
        else if (IsWindowVisible(b->lights)) { RenderLights(b); RenderTitle(b); }
        return r;
    }
    case WM_TIMER:
        if (wp == SampleTimer && b->custom)
        {
            KillTimer(h, SampleTimer);
            COLORREF before = b->barColor;
            int beforeH = b->caption;
            SampleBar(b, !b->measured);
            if (before != b->barColor || beforeH != b->caption) PlaceCustom(b, false);
            return 0;
        }
        break;
    case WM_ACTIVATE:
        // MacStyle kapandı ya da çöktü: eski haline dön
        if (LOWORD(wp) != WA_INACTIVE && !MacStyleAlive()) PostMessageW(h, g_msgDetach, 0, 0);
        break;
    case WM_SETTEXT:
    {
        LRESULT r = DefSubclassProc(h, msg, wp, lp);
        if (IsWindowVisible(b->title)) RenderTitle(b);
        return r;
    }
    case WM_STYLECHANGED:
    {
        LRESULT r = DefSubclassProc(h, msg, wp, lp);
        // Uygulama düğmeleri geri getirdiyse yeniden gizle (stil değişince bir kez daha gelir ama bitsiz)
        auto* ss = reinterpret_cast<STYLESTRUCT*>(lp);
        if (!b->custom && wp == (WPARAM)GWL_STYLE && (ss->styleNew & WS_SYSMENU))
        {
            b->removedStyle |= WS_SYSMENU;
            SetWindowLongPtrW(h, GWL_STYLE, ss->styleNew & ~WS_SYSMENU);
            SetWindowPos(h, nullptr, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
        return r;
    }
    case WM_THEMECHANGED:
    case WM_SETTINGCHANGE:
    case WM_DWMCOLORIZATIONCOLORCHANGED:
    {
        LRESULT r = DefSubclassProc(h, msg, wp, lp);
        if (IsWindowVisible(b->lights)) Place(b, true);
        return r;
    }
    }
    return DefSubclassProc(h, msg, wp, lp);
}

// Chromium/Electron ana penceresi: başlığı kendisi çiziyor (istemci alanı pencerenin tepesinden başlıyor)
bool TryAttachCustom(HWND h, LONG_PTR style, LONG_PTR ex)
{
    if ((style & WS_CHILD) || (style & WS_CAPTION) != WS_CAPTION || !(style & WS_THICKFRAME) || !(style & WS_MAXIMIZEBOX) ||
        (ex & WS_EX_TOOLWINDOW))
        return false;
    if (!IsWindowVisible(h) || IsIconic(h)) return true; // sonra tekrar denenecek
    RECT wr;
    GetWindowRect(h, &wr);
    if (wr.right - wr.left < 300 || wr.bottom - wr.top < 200) return false;
    POINT c{0, 0};
    ClientToScreen(h, &c);
    RECT fr;
    if (FAILED(DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, &fr, sizeof(fr)))) fr = wr;
    if (c.y - fr.top > ExpectedCaption(h) * 0.6) return false; // Windows başlığı var: normal yol
    if (!MacStyleAlive()) return true;

    if (!g_gdiplus)
    {
        GdiplusStartupInput in;
        if (GdiplusStartup(&g_gdiplus, &in, nullptr) != Ok) { g_gdiplus = 0; return true; }
    }
    RegisterClasses();
    auto* b = new Bar();
    b->target = h;
    b->custom = true;
    b->active = GetForegroundWindow() == h;
    Measure(b);
    wchar_t cls[64] = {};
    GetClassNameW(h, cls, 64);
    // Ölçülene kadar varsayılan: Store uygulamalarında 32, Chrome'da sekme satırı
    b->frameHost = !wcscmp(cls, L"ApplicationFrameWindow");
    b->caption = (int)((b->frameHost ? 32 : IsZoomed(h) ? 34 : 41) * b->scale);
    DWORD exStyle = WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
    b->left = CreateWindowExW(exStyle | WS_EX_TRANSPARENT, TitleClass, L"", WS_POPUP, 0, 0, 1, 1, h, nullptr, g_inst, nullptr);
    b->right = CreateWindowExW(exStyle, PatchClass, L"", WS_POPUP, 0, 0, 1, 1, h, nullptr, g_inst, nullptr);
    b->lights = CreateWindowExW(exStyle, LightsClass, L"", WS_POPUP, 0, 0, 1, 1, h, nullptr, g_inst, nullptr);
    if (!b->left || !b->right || !b->lights || !SetWindowSubclass(h, TargetProc, SubclassId, reinterpret_cast<DWORD_PTR>(b)))
    {
        if (b->left) DestroyWindow(b->left);
        if (b->right) DestroyWindow(b->right);
        if (b->lights) DestroyWindow(b->lights);
        delete b;
        SetPropW(h, PropSkip, (HANDLE)1);
        return true;
    }
    SetWindowLongPtrW(b->lights, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(b));
    SetPropW(h, PropBar, b);
    SampleBar(b);
    PlaceCustom(b, true);
    Log(L"eklendi (kendi başlıklı) %ls, satır %d px", cls, b->caption);
    return true;
}

void Attach(HWND h)
{
    if (GetPropW(h, PropBar) || GetPropW(h, PropSkip)) return;
    for (auto old : OldProps) if (GetPropW(h, old)) return;
    if (GetAncestor(h, GA_ROOT) != h) return;

    LONG_PTR style = GetWindowLongPtrW(h, GWL_STYLE), ex = GetWindowLongPtrW(h, GWL_EXSTYLE);
    wchar_t cls[64] = {};
    GetClassNameW(h, cls, 64);
    // Kendi başlığını çizenler: Chromium/Electron ve Store uygulamalarının çerçevesi (Hesap Makinesi, Ayarlar...)
    if ((!wcsncmp(cls, L"Chrome_WidgetWin", 16) || !wcscmp(cls, L"ApplicationFrameWindow")) && TryAttachCustom(h, style, ex)) return;
    bool unsuitable =
        (style & WS_CHILD) || (style & WS_CAPTION) != WS_CAPTION || !(style & WS_SYSMENU) ||
        (ex & WS_EX_TOOLWINDOW) ||
        // Dosya Gezgini bazı sürümlerde katmanlı/yönlendirmesiz olabilir; onda bu iki bit engel değil
        (!(g_explorer && !wcscmp(cls, L"CabinetWClass")) && (ex & (WS_EX_LAYERED | WS_EX_NOREDIRECTIONBITMAP))) ||
        !wcscmp(cls, L"ApplicationFrameWindow") || !wcscmp(cls, L"Windows.UI.Core.CoreWindow") ||
        !wcscmp(cls, L"MozillaWindowClass") || !wcscmp(cls, LightsClass) || !wcscmp(cls, TitleClass) ||
        // Explorer'da sadece Dosya Gezgini pencereleri (masaüstü, görev çubuğu, Başlat vb. değil)
        (g_explorer && wcscmp(cls, L"CabinetWClass") != 0);
    // (Kendi başlığını çizen uygulamalar — Chrome, Electron, Office... — aşağıdaki başlık yüksekliği denetimiyle elenir.)
    if (unsuitable)
    {
        if (style & WS_CAPTION) Log(L"atlandı (uygun değil) sınıf=%ls stil=%llx ex=%llx", cls, (unsigned long long)style, (unsigned long long)ex);
        SetPropW(h, PropSkip, (HANDLE)1);
        return;
    }

    // Henüz görünmüyor: sonra tekrar denenecek
    if (!IsWindowVisible(h) || IsIconic(h)) return;

    Bar probe;
    probe.target = h;
    if (!Measure(&probe)) return;
    int expected = ExpectedCaption(h);
    // Başlığı kendisi çizen (çerçeveyi istemci alanına genişleten) uygulama: dokunma.
    // İstisna: Windows 10 Dosya Gezgini başlığa Hızlı Erişim çubuğu çizer; standart yükseklikteki bant örtülür.
    if (probe.caption < expected * 0.6 || probe.caption > expected * 3)
    {
        if (g_explorer && !IsWindows11()) { probe.covered = true; Measure(&probe); }
        else
        {
            Log(L"atlandı (başlığını kendisi çiziyor) sınıf=%ls başlık=%d beklenen=%d", cls, probe.caption, expected);
            SetPropW(h, PropSkip, (HANDLE)1);
            return;
        }
    }
    if (!MacStyleAlive()) return;

    if (!g_gdiplus)
    {
        GdiplusStartupInput in;
        if (GdiplusStartup(&g_gdiplus, &in, nullptr) != Ok) { g_gdiplus = 0; return; }
    }
    RegisterClasses();

    auto* b = new Bar(probe);
    b->active = GetForegroundWindow() == h;
    DWORD exStyle = WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
    b->title = CreateWindowExW(exStyle | WS_EX_TRANSPARENT, TitleClass, L"", WS_POPUP, 0, 0, 1, 1, h, nullptr, g_inst, nullptr);
    b->lights = CreateWindowExW(exStyle, LightsClass, L"", WS_POPUP, 0, 0, 1, 1, h, nullptr, g_inst, nullptr);
    if (!b->lights || !b->title || !SetWindowSubclass(h, TargetProc, SubclassId, reinterpret_cast<DWORD_PTR>(b)))
    {
        if (b->lights) DestroyWindow(b->lights);
        if (b->title) DestroyWindow(b->title);
        delete b;
        SetPropW(h, PropSkip, (HANDLE)1);
        return;
    }
    SetWindowLongPtrW(b->lights, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(b));
    SetPropW(h, PropBar, b);

    // Windows'un düğmelerini, başlık yazısını ve simgesini gizle
    b->removedStyle = style & WS_SYSMENU;
    SetWindowLongPtrW(h, GWL_STYLE, style & ~WS_SYSMENU);
    WTA_OPTIONS opt{WTNCA_NODRAWCAPTION | WTNCA_NODRAWICON, WTNCA_NODRAWCAPTION | WTNCA_NODRAWICON};
    SetWindowThemeAttribute(h, WTA_NONCLIENT, &opt, sizeof(opt));
    SetWindowPos(h, nullptr, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    Place(b);
    Log(L"eklendi %ls%ls, başlık %d px", cls, b->covered ? L" (örtülü)" : L"", b->caption);
}

void Detach(Bar* b)
{
    HWND h = b->target;
    RemoveWindowSubclass(h, TargetProc, SubclassId);
    RemovePropW(h, PropBar);
    if (b->lights) DestroyWindow(b->lights);
    if (b->title) DestroyWindow(b->title);
    if (b->left) DestroyWindow(b->left);
    if (b->right) DestroyWindow(b->right);
    KillTimer(h, SampleTimer);
    if (b->custom) { delete b; return; } // uygulamanın stiline/temasına hiç dokunulmadı
    if (b->rounded) SetWindowRgn(h, nullptr, TRUE);
    if (b->removedStyle) SetWindowLongPtrW(h, GWL_STYLE, GetWindowLongPtrW(h, GWL_STYLE) | b->removedStyle);
    WTA_OPTIONS opt{0, WTNCA_NODRAWCAPTION | WTNCA_NODRAWICON};
    SetWindowThemeAttribute(h, WTA_NONCLIENT, &opt, sizeof(opt));
    SetWindowPos(h, nullptr, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    delete b;
}

BOOL CALLBACK AttachEach(HWND h, LPARAM) { Attach(h); return TRUE; }

BOOL CALLBACK DetachEach(HWND h, LPARAM)
{
    if (auto* b = static_cast<Bar*>(GetPropW(h, PropBar))) Detach(b);
    RemovePropW(h, PropSkip); // tekrar açılınca yeniden değerlendirilsin
    return TRUE;
}

// Aynı pencere için her mesajda yeniden değerlendirme yapma (iş parçacığı başına küçük önbellek)
thread_local HWND t_lastRoot;
thread_local DWORD t_lastTry;
// CBT kancasında pencere henüz etkinleşirken değiştirilmez: iş parçacığının sıradaki boş anına ertelenir
thread_local HWND t_pending[8];
thread_local int t_pendingCount;
thread_local UINT_PTR t_timer;

void Init()
{
    if (g_msgAttach) return;
    g_msgAttach = RegisterWindowMessageW(L"MacStyle.TitleBars.Attach");
    g_msgDetach = RegisterWindowMessageW(L"MacStyle.TitleBars.Detach");
}

void CALLBACK AttachPending(HWND, UINT, UINT_PTR id, DWORD)
{
    KillTimer(nullptr, id);
    t_timer = 0;
    int n = t_pendingCount;
    t_pendingCount = 0;
    for (int i = 0; i < n; ++i)
        if (IsWindow(t_pending[i])) Attach(t_pending[i]);
}

void Queue(HWND h)
{
    if (!h) return;
    HWND root = GetAncestor(h, GA_ROOT);
    if (!root || GetPropW(root, PropBar) || GetPropW(root, PropSkip)) return;
    for (int i = 0; i < t_pendingCount; ++i) if (t_pending[i] == root) return;
    if (t_pendingCount < 8) t_pending[t_pendingCount++] = root;
    if (!t_timer) t_timer = SetTimer(nullptr, 0, 30, AttachPending);
}

} // namespace

// ---------------------------------------------------------------- Kancalar

// Kalıcı kanca: pencere etkinleşince / odak alınca (her mesajda değil → çok hafif)
extern "C" __declspec(dllexport) LRESULT CALLBACK CBTProc(int code, WPARAM wp, LPARAM lp)
{
    if (g_allowed && (code == HCBT_ACTIVATE || code == HCBT_SETFOCUS))
    {
        Init();
        Queue(reinterpret_cast<HWND>(wp));
    }
    return CallNextHookEx(nullptr, code, wp, lp);
}

// Geçici kanca (etkinleştirmeden sonra birkaç saniye): zaten açık pencereler hemen Mac düğmelerini alsın
extern "C" __declspec(dllexport) LRESULT CALLBACK GetMsgProc(int code, WPARAM wp, LPARAM lp)
{
    if (code == HC_ACTION && g_allowed && wp == PM_REMOVE)
    {
        Init();
        auto* m = reinterpret_cast<MSG*>(lp);
        if (m->message == g_msgDetach)
        {
            EnumThreadWindows(GetCurrentThreadId(), DetachEach, 0);
            t_lastRoot = nullptr;
        }
        else if (m->message == g_msgAttach)
        {
            EnumThreadWindows(GetCurrentThreadId(), AttachEach, 0);
        }
        else if (m->hwnd)
        {
            HWND root = GetAncestor(m->hwnd, GA_ROOT);
            DWORD now = GetTickCount();
            if (root && (root != t_lastRoot || now - t_lastTry > 500))
            {
                t_lastRoot = root;
                t_lastTry = now;
                if (!GetPropW(root, PropBar) && !GetPropW(root, PropSkip)) Attach(root);
            }
        }
    }
    return CallNextHookEx(nullptr, code, wp, lp);
}

BOOL WINAPI DllMain(HINSTANCE inst, DWORD reason, LPVOID)
{
    if (reason != DLL_PROCESS_ATTACH) return TRUE;
    g_inst = inst;
    DisableThreadLibraryCalls(inst);

    wchar_t path[MAX_PATH] = {};
    GetModuleFileNameW(nullptr, path, MAX_PATH);
    const wchar_t* exe = wcsrchr(path, L'\\');
    exe = exe ? exe + 1 : path;
    // MacStyle kancayı kurmak için DLL'i kendisi de yükler: orada yüklenmeli ama çalışmamalı
    wcsncpy(g_exe, exe, MAX_PATH - 1);
    if (_wcsicmp(exe, L"MacStyle.exe") == 0 || _wcsicmp(exe, L"MacStyleTitleBars32.exe") == 0) { g_allowed = false; return TRUE; }
    g_explorer = _wcsicmp(exe, L"explorer.exe") == 0;
    if (_wcsicmp(exe, L"Discord.exe") == 0) g_coverDip = 96; // Discord'un düğmeleri daha dar

    // Oyun, anti-cheat, tarayıcı...: bu sürece hiç yüklenme
    if (IsExcludedProcess())
    {
        if (_wcsicmp(exe, L"explorer.exe") == 0) Log(L"explorer'a yüklenmedi (oyun/hariç tutma denetimi)");
        return FALSE;
    }

    // Kanca kaldırılsa da DLL bu süreçten atılmasın: alt sınıflama yordamı hep geçerli kalsın
    HMODULE self;
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_PIN | GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
                       reinterpret_cast<LPCWSTR>(&DllMain), &self);
    g_allowed = true;
    Log(L"yüklendi");
    return TRUE;
}
