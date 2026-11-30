// MacStyle — macOS tarzı kilit ekranı (Windhawk gerektirmez).
//
// MacStyle, ekran kilitlenince bu DLL'i Windows'un kilit ekranı uygulamasına (LockApp.exe) yükler.
// DLL kilit ekranının arayüz iş parçacığına bağlanır ve saniyede bir:
//   • saati ve tarihi bulur (adıyla: Time/TimeText, Date/DateText; bulamazsa en büyük "12:34" yazısı),
//   • tarihi üste, büyük saati altına, ikisini ekranın ortasına taşır (yerleşime dokunmadan, kaydırarak),
//   • yazıları yarı kalın, hafif saydam beyaz yapar,
//   • widget'ları, durum simgelerini, resim bilgisini ve karartmayı gizler,
//   • dakika değişince yeni saat aşağıdan kayarak belirir.
// Tema (Sonoma, Tahoe, Minimal, Dikey) ve animasyon, MacStyle'ın yazdığı settings.ini'den okunur
// (DLL klasörünün bir üstü; kilit ekranı korumalı olduğu için oraya okuma izni verilmiştir).
//
// XAML'e WinRT ABI ile erişir; arayüz tanımları (xaml_abi.h) Windows.winmd'den otomatik üretilir (native/gen).
// Derleme: native/LockScreen/build.sh (MinGW) → MacStyle/Native/MacStyleLock.dll

#ifndef UNICODE
#define UNICODE
#endif
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <roapi.h>
#include <winstring.h>
#include <cmath>
#include <vector>
#include <cwctype>
#include <cwchar>
#include <cstring>
#include <cstdarg>
#include <cstdio>
#include "xaml_abi.h"

using namespace xabi;

namespace {

// ---------------------------------------------------------------- Küçük yardımcılar

// COM işaretçisi (sahiplik): kapsam bitince Release
template <typename T>
struct Ptr
{
    T* p = nullptr;
    Ptr() = default;
    Ptr(const Ptr&) = delete;
    Ptr& operator=(const Ptr&) = delete;
    ~Ptr() { reset(); }
    void reset() { if (p) { p->Release(); p = nullptr; } }
    T** put() { reset(); return &p; }
    T* operator->() const { return p; }
    explicit operator bool() const { return p != nullptr; }
    void attach(T* x) { reset(); p = x; }
    T* detach() { T* x = p; p = nullptr; return x; }
};

template <typename T>
T* As(IUnknown* u)
{
    T* r = nullptr;
    if (u) u->QueryInterface(T::iid, reinterpret_cast<void**>(&r));
    return r;
}

struct HStr
{
    HSTRING h = nullptr;
    ~HStr() { if (h) WindowsDeleteString(h); }
    const wchar_t* c() const { UINT32 n; const wchar_t* s = WindowsGetStringRawBuffer(h, &n); return s ? s : L""; }
};

HSTRING Make(const wchar_t* s)
{
    HSTRING h = nullptr;
    WindowsCreateString(s, (UINT32)wcslen(s), &h);
    return h;
}

template <typename T>
T* Factory(const wchar_t* cls)
{
    HSTRING name = Make(cls);
    T* f = nullptr;
    RoGetActivationFactory(name, T::iid, reinterpret_cast<void**>(&f));
    WindowsDeleteString(name);
    return f;
}

IVisualTreeHelperStatics* g_tree;

// Tanı kaydı: kilit ekranının kendi geçici klasörü (korumalı uygulama sadece oraya yazabilir):
// %LOCALAPPDATA%\Packages\Microsoft.LockApp_cw5n1h2txyewy\AC\Temp\MacStyleLock.log  (128 KB'ı geçince yazmaz)
void Log(const wchar_t* fmt, ...)
{
    wchar_t path[MAX_PATH];
    DWORD n = GetTempPathW(MAX_PATH - 20, path);
    if (!n) return;
    wcscat(path, L"MacStyleLock.log");
    HANDLE f = CreateFileW(path, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, 0, nullptr);
    if (f == INVALID_HANDLE_VALUE) return;
    LARGE_INTEGER size{};
    if (GetFileSizeEx(f, &size) && size.QuadPart < 128 * 1024)
    {
        wchar_t msg[700];
        va_list a;
        va_start(a, fmt);
        vswprintf(msg, 700, fmt, a);
        va_end(a);
        SYSTEMTIME t;
        GetLocalTime(&t);
        wchar_t line[800];
        int len = swprintf(line, 800, L"%02d:%02d:%02d.%03d %ls\r\n", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, msg);
        char utf8[2400];
        int un = len > 0 ? WideCharToMultiByte(CP_UTF8, 0, line, len, utf8, sizeof(utf8), nullptr, nullptr) : 0;
        DWORD written;
        if (un > 0) WriteFile(f, utf8, (DWORD)un, &written, nullptr);
    }
    CloseHandle(f);
}

const wchar_t* NameOf(IUnknown* u, wchar_t* buf, int cap)
{
    buf[0] = 0;
    IFrameworkElement* fe = nullptr;
    if (u) u->QueryInterface(IFrameworkElement::iid, reinterpret_cast<void**>(&fe));
    if (!fe) return buf;
    HSTRING h = nullptr;
    if (SUCCEEDED(fe->get_Name(&h)) && h) { UINT32 n; const wchar_t* s = WindowsGetStringRawBuffer(h, &n); wcsncpy(buf, s ? s : L"", cap - 1); buf[cap - 1] = 0; WindowsDeleteString(h); }
    fe->Release();
    return buf;
}

// ---------------------------------------------------------------- Ağaçta gezinme

int ChildCount(IDependencyObject* d)
{
    INT32 n = 0;
    if (FAILED(g_tree->GetChildrenCount(d, &n))) return 0;
    return n;
}

IDependencyObject* Child(IDependencyObject* d, int i)
{
    IInspectable* c = nullptr;
    if (FAILED(g_tree->GetChild(d, i, &c)) || !c) return nullptr;
    auto* r = As<IDependencyObject>(c);
    c->Release();
    return r;
}

IDependencyObject* Parent(IDependencyObject* d)
{
    IInspectable* c = nullptr;
    if (FAILED(g_tree->GetParent(d, &c)) || !c) return nullptr;
    auto* r = As<IDependencyObject>(c);
    c->Release();
    return r;
}

bool NameIs(IDependencyObject* d, const wchar_t* const* names, int count)
{
    Ptr<IFrameworkElement> fe;
    fe.attach(As<IFrameworkElement>(d));
    if (!fe) return false;
    HStr n;
    if (FAILED(fe->get_Name(&n.h))) return false;
    for (int i = 0; i < count; ++i)
        if (!wcscmp(n.c(), names[i])) return true;
    return false;
}

template <typename F>
void Walk(IDependencyObject* d, F&& visit, int depth = 0)
{
    if (!d || depth > 60) return;
    visit(d);
    int n = ChildCount(d);
    for (int i = 0; i < n; ++i)
    {
        Ptr<IDependencyObject> c;
        c.attach(Child(d, i));
        if (c) Walk(c.p, visit, depth + 1);
    }
}

// Windows saati "11:30" diye değil, yön işaretleri (U+200E, U+202A...) ve "∶" (U+2236) ile yazar
bool IsColon(wchar_t c) { return c == L':' || c == 0x2236 || c == 0xFF1A; }
bool IsMark(wchar_t c) { return c == 0x200E || c == 0x200F || (c >= 0x202A && c <= 0x202E) || (c >= 0x2066 && c <= 0x2069); }

// Yön işaretleri atılmış saat metni
void Clean(const wchar_t* in, wchar_t* out, int cap)
{
    int n = 0;
    for (; *in && n < cap - 1; ++in) if (!IsMark(*in)) out[n++] = *in;
    out[n] = 0;
}

bool LooksLikeTime(const wchar_t* raw)
{
    wchar_t t[64];
    Clean(raw, t, 64);
    for (const wchar_t* c = t; *c; ++c)
        if (IsColon(*c) && c > t && iswdigit(c[-1]) && iswdigit(c[1])) return true;
    return false;
}

// ---------------------------------------------------------------- Tema

struct Theme
{
    double clock;    // saat yazı boyu (ekran yüksekliğinin oranı)
    UINT16 weight;   // yazı kalınlığı
    double date;     // tarih yazı boyu (saatin oranı)
    double top;      // üstten uzaklık (ekran yüksekliğinin oranı)
    double opacity;  // saatin saydamlığı
    bool vertical;   // saat ve dakika alt alta
};

const Theme kSonoma{0.125, 600, 0.21, 0.09, 0.92, false};
const Theme kTahoe{0.21, 700, 0.12, 0.07, 0.80, false};
const Theme kMinimal{0.075, 500, 0.30, 0.06, 0.95, false};
const Theme kVertical{0.17, 700, 0.14, 0.08, 0.90, true};

Theme g_theme = kSonoma;
bool g_animate = true;
FILETIME g_settingsTime;
wchar_t g_settingsPath[MAX_PATH];

// settings.ini: "theme=sonoma|tahoe|minimal|vertical", "animate=1|0". Değiştiyse true döner.
bool ReadSettings()
{
    if (!g_settingsPath[0]) return false;
    HANDLE f = CreateFileW(g_settingsPath, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, 0, nullptr);
    if (f == INVALID_HANDLE_VALUE) return false;
    FILETIME t{};
    GetFileTime(f, nullptr, nullptr, &t);
    if (CompareFileTime(&t, &g_settingsTime) == 0) { CloseHandle(f); return false; }
    g_settingsTime = t;
    char buf[512] = {};
    DWORD read = 0;
    ReadFile(f, buf, sizeof(buf) - 1, &read, nullptr);
    CloseHandle(f);
    Theme th = kSonoma;
    if (strstr(buf, "theme=tahoe")) th = kTahoe;
    else if (strstr(buf, "theme=minimal")) th = kMinimal;
    else if (strstr(buf, "theme=vertical")) th = kVertical;
    g_theme = th;
    g_animate = !strstr(buf, "animate=0");
    return true;
}

// ---------------------------------------------------------------- Durum (arayüz iş parçacığında)

const wchar_t* const kClock[] = {L"Time", L"TimeText", L"ClockText"};
const wchar_t* const kDate[] = {L"Date", L"DateText"};
const wchar_t* const kExtras[] = {
    L"WidgetCanvasPanel", L"WidgetCanvasContainer", L"LockCreativeOverlay", L"LockBingSearchExperience",
    L"StatusProviderPanel", L"StatusProviderPanelV2", L"BadgePanel", L"DetailedStatusPanel",
};
const wchar_t* const kDim[] = {L"DimmingOverlayNoPassword", L"DimmingOverlayPassword", L"DimmingOverlay"};

ITextBlock* g_clock;
ITextBlock* g_date;
ITranslateTransform* g_clockMove;
ITranslateTransform* g_dateMove;
wchar_t g_lastText[256];
double g_lastW, g_lastH;
wchar_t g_lastClock[64];      // saatin son (Windows'un yazdığı) metni: değişince animasyon
double g_clockX, g_clockY;    // saatin yerleştiği öteleme (animasyon buna göre)
double g_targetTop, g_targetDateTop; // saatin ve tarihin ekrandaki hedef üst kenarı
DWORD g_animStart;
volatile LONG g_animating;    // iş parçacığı bu sürede kilit ekranını sık uyandırır
const DWORD kAnimMs = 420;

void ReleaseAll()
{
    if (g_clock) { g_clock->Release(); g_clock = nullptr; }
    if (g_date) { g_date->Release(); g_date = nullptr; }
    if (g_clockMove) { g_clockMove->Release(); g_clockMove = nullptr; }
    if (g_dateMove) { g_dateMove->Release(); g_dateMove = nullptr; }
    g_lastText[0] = 0;
    g_lastClock[0] = 0;
    g_lastW = g_lastH = 0;
    InterlockedExchange(&g_animating, 0);
}

double FontSizeOf(ITextBlock* t)
{
    DOUBLE v = 0;
    t->get_FontSize(&v);
    return v;
}

void Find(IDependencyObject* root)
{
    ITextBlock *clock = nullptr, *date = nullptr, *biggest = nullptr;
    Walk(root, [&](IDependencyObject* d)
    {
        auto* tb = As<ITextBlock>(d);
        if (!tb) return;
        if (!clock && NameIs(d, kClock, 3)) { clock = tb; tb->AddRef(); }
        else if (!date && NameIs(d, kDate, 2)) { date = tb; tb->AddRef(); }
        HStr text;
        if (SUCCEEDED(tb->get_Text(&text.h)) && LooksLikeTime(text.c()) && (!biggest || FontSizeOf(tb) > FontSizeOf(biggest)))
        {
            if (biggest) biggest->Release();
            biggest = tb;
            tb->AddRef();
        }
        tb->Release();
    });
    if (!clock && biggest) { clock = biggest; biggest = nullptr; }
    if (biggest) biggest->Release();
    if (clock && !date)
    {
        // Tarih: saatin kardeşi olan, boş olmayan diğer yazı
        Ptr<IDependencyObject> cd;
        cd.attach(As<IDependencyObject>(clock));
        Ptr<IDependencyObject> parent;
        parent.attach(cd ? Parent(cd.p) : nullptr);
        if (parent)
            for (int i = 0, n = ChildCount(parent.p); i < n && !date; ++i)
            {
                Ptr<IDependencyObject> c;
                c.attach(Child(parent.p, i));
                if (!c) continue;
                auto* tb = As<ITextBlock>(c.p);
                if (!tb) continue;
                HStr text;
                if (tb != clock && SUCCEEDED(tb->get_Text(&text.h)) && text.c()[0]) { date = tb; continue; }
                tb->Release();
            }
    }
    g_clock = clock;
    g_date = date;
}

ITranslateTransform* NewMove()
{
    HSTRING name = Make(L"Windows.UI.Xaml.Media.TranslateTransform");
    IInspectable* obj = nullptr;
    RoActivateInstance(name, &obj);
    WindowsDeleteString(name);
    if (!obj) return nullptr;
    auto* t = As<ITranslateTransform>(obj);
    obj->Release();
    return t;
}

void Attach(ITextBlock* tb, ITranslateTransform* move)
{
    Ptr<IUIElement> ui;
    ui.attach(As<IUIElement>(tb));
    Ptr<ITransform> tr;
    tr.attach(As<ITransform>(move));
    if (ui && tr) ui->put_RenderTransform(tr.p);
}

void StyleText(ITextBlock* tb, double size, double opacity)
{
    tb->put_FontSize(size);
    tb->put_FontWeight(FontWeight{600}); // yarı kalın
    tb->put_TextAlignment(1 /*Left: ortalamayı biz yapıyoruz*/);
    // Windows 11'de "Segoe UI Variable Display", Windows 10'da Segoe UI (yoksa otomatik geçer)
    if (auto* f = Factory<IFontFamilyFactory>(L"Windows.UI.Xaml.Media.FontFamily"))
    {
        HSTRING fam = Make(L"Segoe UI Variable Display, Segoe UI");
        IInspectable *inner = nullptr, *font = nullptr;
        if (SUCCEEDED(f->CreateInstanceWithName(fam, nullptr, &inner, &font)) && font) tb->put_FontFamily(font);
        if (font) font->Release();
        if (inner) inner->Release();
        WindowsDeleteString(fam);
        f->Release();
    }
    Ptr<IUIElement> ui;
    ui.attach(As<IUIElement>(tb));
    if (ui) ui->put_Opacity(opacity);
}

void Hide(IDependencyObject* root, const wchar_t* const* names, int count, bool opacityOnly)
{
    Walk(root, [&](IDependencyObject* d)
    {
        if (!NameIs(d, names, count)) return;
        Ptr<IUIElement> ui;
        ui.attach(As<IUIElement>(d));
        if (!ui) return;
        if (opacityOnly) ui->put_Opacity(0);
        else ui->put_Visibility(1 /*Collapsed*/);
    });
}

Point PositionOf(ITextBlock* tb, IUIElement* root)
{
    Point p{0, 0};
    Ptr<IUIElement> ui;
    ui.attach(As<IUIElement>(tb));
    if (!ui) return p;
    IInspectable* gt = nullptr;
    if (FAILED(ui->TransformToVisual(root, &gt)) || !gt) return p;
    Ptr<IGeneralTransform> g;
    g.attach(As<IGeneralTransform>(gt));
    gt->Release();
    if (g) g->TransformPoint(Point{0, 0}, &p);
    return p;
}

Size DesiredOf(ITextBlock* tb)
{
    Size s{0, 0};
    Ptr<IUIElement> ui;
    ui.attach(As<IUIElement>(tb));
    if (ui) ui->get_DesiredSize(&s);
    return s;
}

// ---------------------------------------------------------------- Konuma göre gizleme
// Windows sürümleri arasında haber/widget/durum öğelerinin adları değişiyor. Adı bilinmese de: saat ve tarih
// dışında, ekranın alt yarısındaki ve sağ üst köşesindeki (tam ekran olmayan) her öğe gizlenir.

IUnknown* Identity(IUnknown* u)
{
    IUnknown* id = nullptr;
    if (u) u->QueryInterface(IID_IUnknown, reinterpret_cast<void**>(&id));
    if (id) id->Release(); // sadece karşılaştırma için (nesne ağaçta yaşıyor)
    return id;
}

std::vector<IUnknown*> g_keep;      // saat, tarih
std::vector<IUnknown*> g_ancestors; // onların üst öğeleri (gizlenmez, içine girilir)

bool Contains(const std::vector<IUnknown*>& v, IUnknown* x)
{
    for (auto* y : v) if (y == x) return true;
    return false;
}

void CollectAncestors(ITextBlock* tb)
{
    if (!tb) return;
    g_keep.push_back(Identity(tb));
    Ptr<IDependencyObject> cur;
    cur.attach(As<IDependencyObject>(tb));
    for (int i = 0; i < 80 && cur; ++i)
    {
        Ptr<IDependencyObject> parent;
        parent.attach(Parent(cur.p));
        if (!parent) break;
        g_ancestors.push_back(Identity(parent.p));
        cur.attach(parent.detach());
    }
}

void HideByPlace(IDependencyObject* d, IUIElement* rootUi, double W, double H, int depth)
{
    if (!d || depth > 60) return;
    IUnknown* id = Identity(d);
    if (Contains(g_keep, id)) return; // saatin/tarihin kendisi ve içi
    if (!Contains(g_ancestors, id) && depth > 0)
    {
        Ptr<IFrameworkElement> fe;
        fe.attach(As<IFrameworkElement>(d));
        Ptr<IUIElement> ui;
        ui.attach(As<IUIElement>(d));
        if (fe && ui)
        {
            DOUBLE w = 0, h = 0;
            fe->get_ActualWidth(&w);
            fe->get_ActualHeight(&h);
            if (w > 0 && h > 0 && w < W * 0.95 && h < H * 0.6)
            {
                Point at{0, 0};
                IInspectable* gt = nullptr;
                if (SUCCEEDED(ui->TransformToVisual(rootUi, &gt)) && gt)
                {
                    Ptr<IGeneralTransform> g;
                    g.attach(As<IGeneralTransform>(gt));
                    gt->Release();
                    if (g) g->TransformPoint(Point{0, 0}, &at);
                }
                bool bottom = at.Y > H * 0.5;
                bool topRight = at.Y < H * 0.25 && at.X > W * 0.55;
                if (bottom || topRight)
                {
                    INT32 vis = 0;
                    ui->get_Visibility(&vis);
                    if (vis == 0)
                    {
                        wchar_t nm[64];
                        Log(L"gizlendi: '%ls' %.0fx%.0f @ %.0f,%.0f", NameOf(d, nm, 64), w, h, at.X, at.Y);
                        ui->put_Visibility(1 /*Collapsed*/);
                    }
                    return;
                }
            }
        }
    }
    int n = ChildCount(d);
    for (int i = 0; i < n; ++i)
    {
        Ptr<IDependencyObject> c;
        c.attach(Child(d, i));
        if (c) HideByPlace(c.p, rootUi, W, H, depth + 1);
    }
}

// Saat ve tarih ekranın ortasına (tarih üstte). Yerleşim değişmez, sadece kaydırılır.
void Position(IUIElement* rootUi, double W, double H)
{
    g_clockMove->put_X(0); g_clockMove->put_Y(0);
    if (g_dateMove) { g_dateMove->put_X(0); g_dateMove->put_Y(0); }
    rootUi->UpdateLayout();

    double top = H * g_theme.top;
    double dateH = 0;
    if (g_date && g_dateMove)
    {
        Point at = PositionOf(g_date, rootUi);
        Size sz = DesiredOf(g_date);
        dateH = sz.Height;
        g_dateMove->put_X(W / 2 - sz.Width / 2 - at.X);
        g_dateMove->put_Y(top - at.Y);
        g_targetDateTop = top;
    }
    Point at = PositionOf(g_clock, rootUi);
    Size sz = DesiredOf(g_clock);
    double clockTop = top + dateH - sz.Height * (g_theme.vertical ? 0.05 : 0.12); // rakamların üst boşluğu kadar yukarı
    g_clockX = W / 2 - sz.Width / 2 - at.X;
    g_clockY = clockTop - at.Y;
    g_targetTop = clockTop;
    Log(L"konum: ekran %.0fx%.0f, saat yeri %.0f,%.0f boyu %.0fx%.0f → kaydırma %.0f,%.0f; tarih yüksekliği %.0f",
        W, H, at.X, at.Y, sz.Width, sz.Height, g_clockX, g_clockY, dateH);
    g_clockMove->put_X(g_clockX);
    g_clockMove->put_Y(g_clockY);
}

// Dakika değişti: yeni saat biraz aşağıdan kayarak ve belirerek yerine gelir (ease-out)
void Animate(double H)
{
    if (!g_animating || !g_clockMove) return;
    DWORD t = GetTickCount() - g_animStart;
    double p = t >= kAnimMs ? 1.0 : t / (double)kAnimMs;
    double e = 1 - (1 - p) * (1 - p) * (1 - p);
    g_clockMove->put_Y(g_clockY + (1 - e) * H * 0.035);
    Ptr<IUIElement> ui;
    ui.attach(As<IUIElement>(g_clock));
    if (ui) ui->put_Opacity(g_theme.opacity * (0.15 + 0.85 * e));
    if (p >= 1) InterlockedExchange(&g_animating, 0);
}

// Saat metnini biz yazarız: Windows'un biçimi (yön işaretleri, ÖÖ/ÖS) korunur, saat/dakika bizim saatimizden.
// Dikey temada "12\n34". Böylece tema değişince metin geri döner ve Windows metni güncellemese bile saat ilerler.
wchar_t g_winText[64];   // Windows'un yazdığı son metin (biçim örneği)
bool g_h24 = true, g_hpad = true;

void OwnClockText()
{
    if (!g_clock) return;
    HStr t;
    if (FAILED(g_clock->get_Text(&t.h))) return;
    const wchar_t* cur = t.c();
    if (!wcschr(cur, L'\n') && LooksLikeTime(cur) && wcscmp(cur, g_winText) != 0)
    {
        wcsncpy(g_winText, cur, 63);
        int hv = 0, len = 0;
        const wchar_t* c = cur;
        while (*c && !iswdigit(*c)) ++c;
        for (; iswdigit(*c); ++c, ++len) hv = hv * 10 + (*c - L'0');
        SYSTEMTIME st;
        GetLocalTime(&st);
        g_h24 = hv == 0 || hv > 12 || hv == st.wHour;
        g_hpad = len >= 2;
    }
    if (!g_winText[0]) return;
    SYSTEMTIME st;
    GetLocalTime(&st);
    int hour = g_h24 ? st.wHour : (st.wHour % 12 == 0 ? 12 : st.wHour % 12);
    wchar_t hs[8], ms[8], out[96];
    swprintf(hs, 8, g_hpad ? L"%02d" : L"%d", hour);
    swprintf(ms, 8, L"%02d", st.wMinute);
    if (g_theme.vertical) swprintf(out, 96, L"%ls\n%ls", hs, ms);
    else
    {
        // Örnek metindeki ilk rakam grubu saat, ikincisi dakika; geri kalan aynen
        int n = 0, run = 0;
        for (const wchar_t* c = g_winText; *c && n < 90;)
        {
            if (iswdigit(*c) && run < 2)
            {
                for (const wchar_t* r = run == 0 ? hs : ms; *r; ++r) out[n++] = *r;
                while (iswdigit(*c)) ++c;
                ++run;
            }
            else out[n++] = *c++;
        }
        out[n] = 0;
    }
    if (wcscmp(out, cur) == 0) return;
    HSTRING v = Make(out);
    g_clock->put_Text(v);
    WindowsDeleteString(v);
}

void Apply()
{
    static DWORD lastSettings;
    if (GetTickCount() - lastSettings > 2000)
    {
        lastSettings = GetTickCount();
        if (ReadSettings()) { Log(L"ayar değişti (tema boyu %.3f, dikey %d)", g_theme.clock, g_theme.vertical); ReleaseAll(); }
    }
    if (!g_tree) g_tree = Factory<IVisualTreeHelperStatics>(L"Windows.UI.Xaml.Media.VisualTreeHelper");
    if (!g_tree) return;
    Ptr<IWindowStatics> ws;
    ws.attach(Factory<IWindowStatics>(L"Windows.UI.Xaml.Window"));
    if (!ws) return;
    IInspectable* wi = nullptr;
    if (FAILED(ws->get_Current(&wi)) || !wi) return;
    Ptr<IWindow> window;
    window.attach(As<IWindow>(wi));
    wi->Release();
    if (!window) return;
    IInspectable* ci = nullptr;
    if (FAILED(window->get_Content(&ci)) || !ci) return;
    Ptr<IDependencyObject> root;
    root.attach(As<IDependencyObject>(ci));
    Ptr<IUIElement> rootUi;
    rootUi.attach(As<IUIElement>(ci));
    Ptr<IFrameworkElement> rootFe;
    rootFe.attach(As<IFrameworkElement>(ci));
    ci->Release();
    if (!root || !rootUi || !rootFe) return;

    // Saat ağaçtan çıktıysa (kilit ekranı yeniden kuruldu) baştan bul
    if (g_clock)
    {
        Ptr<IDependencyObject> cd;
        cd.attach(As<IDependencyObject>(g_clock));
        Ptr<IDependencyObject> p;
        p.attach(cd ? Parent(cd.p) : nullptr);
        if (!p) ReleaseAll();
    }

    DOUBLE W = 0, H = 0;
    rootFe->get_ActualWidth(&W);
    rootFe->get_ActualHeight(&H);
    if (W <= 0 || H <= 0) return;

    if (!g_clock)
    {
        Find(root.p);
        if (!g_clock) { static DWORD lastMiss; if (GetTickCount() - lastMiss > 5000) { lastMiss = GetTickCount(); Log(L"saat bulunamadı"); } return; }
        {
            wchar_t nm[64];
            HStr t;
            g_clock->get_Text(&t.h);
            Log(L"saat bulundu: '%ls' metin '%ls' boy %.0f; tarih %ls; tema boyu %.3f kalınlık %u", NameOf(g_clock, nm, 64), t.c(),
                FontSizeOf(g_clock), g_date ? L"var" : L"yok", g_theme.clock, g_theme.weight);
        }
        double size = H * g_theme.clock;
        StyleText(g_clock, size, g_theme.opacity);
        g_clock->put_FontWeight(FontWeight{g_theme.weight});
        if (g_theme.vertical)
        {
            g_clock->put_TextAlignment(0 /*Center*/);
            g_clock->put_LineStackingStrategy(1 /*BlockLineHeight*/);
            g_clock->put_LineHeight(size * 0.86);
        }
        else
        {
            g_clock->put_LineStackingStrategy(0 /*MaxHeight*/);
            g_clock->put_LineHeight(0 /*otomatik*/);
        }
        g_clockMove = NewMove();
        if (g_clockMove) Attach(g_clock, g_clockMove);
        if (g_date)
        {
            StyleText(g_date, size * g_theme.date < 18 ? 18 : size * g_theme.date, 0.88);
            g_dateMove = NewMove();
            if (g_dateMove) Attach(g_date, g_dateMove);
        }
        Hide(root.p, kExtras, sizeof(kExtras) / sizeof(*kExtras), false);
        Hide(root.p, kDim, sizeof(kDim) / sizeof(*kDim), true);
        // Adı bilinmeyen haber/widget/durum öğeleri: konuma göre (saat ve tarihin özgün yeri korunarak)
        g_keep.clear();
        g_ancestors.clear();
        CollectAncestors(g_clock);
        CollectAncestors(g_date);
        HideByPlace(root.p, rootUi.p, W, H, 0);
        g_lastText[0] = 0;
    }
    if (!g_clockMove) return;
    OwnClockText();

    // Dakika değişti mi (Windows'un yazdığı metin)? → animasyon
    {
        HStr t;
        g_clock->get_Text(&t.h);
        // Sadece rakamlar karşılaştırılır ("12:34" ile dikey temanın "12\n34"ü aynı saat)
        wchar_t digits[64] = {};
        int n = 0;
        for (const wchar_t* c = t.c(); *c && n < 63; ++c) if (iswdigit(*c)) digits[n++] = *c;
        if (wcscmp(digits, g_lastClock) != 0)
        {
            bool first = g_lastClock[0] == 0;
            wcsncpy(g_lastClock, digits, 63);
            if (!first && g_animate) { g_animStart = GetTickCount(); InterlockedExchange(&g_animating, 1); }
        }
    }

    // Dakika ya da ekran boyutu değişince yeniden ortala
    wchar_t text[256] = {};
    {
        HStr t, d;
        g_clock->get_Text(&t.h);
        if (g_date) g_date->get_Text(&d.h);
        swprintf(text, 256, L"%ls|%ls", t.c(), g_date ? d.c() : L"");
    }
    // Kilit ekranı sonradan öğe yükleyebilir (haberler) ve düzen değişince saatin kendi yeri kayar:
    // saniyede bir yeniden gizle; saat/tarih hedefinden kaydıysa yeniden ortala
    static DWORD lastSweep;
    bool drift = false;
    if (!g_animating && GetTickCount() - lastSweep > 1000)
    {
        lastSweep = GetTickCount();
        HideByPlace(root.p, rootUi.p, W, H, 0);
        Point at = PositionOf(g_clock, rootUi.p);
        Size sz = DesiredOf(g_clock);
        drift = std::fabs(at.Y - g_targetTop) > 2 || std::fabs(at.X + sz.Width / 2 - W / 2) > 2;
        if (g_date && g_dateMove)
        {
            Point dat = PositionOf(g_date, rootUi.p);
            Size dsz = DesiredOf(g_date);
            drift = drift || std::fabs(dat.Y - g_targetDateTop) > 2 || std::fabs(dat.X + dsz.Width / 2 - W / 2) > 2;
        }
        if (drift) Log(L"saat kaydı (%.0f,%.0f): yeniden ortalanıyor", at.X, at.Y);
    }
    if (drift || wcscmp(text, g_lastText) != 0 || W != g_lastW || H != g_lastH)
    {
        wcsncpy(g_lastText, text, 255);
        g_lastW = W;
        g_lastH = H;
        Position(rootUi.p, W, H);
    }
    Animate(H);
}

// ---------------------------------------------------------------- İş parçacıkları

HHOOK g_hook;
HWND g_ui;
DWORD g_lastTick;

LRESULT CALLBACK GetMsgProc(int code, WPARAM wp, LPARAM lp)
{
    if (code >= 0)
    {
        DWORD now = GetTickCount();
        // Normalde 0,2 sn'de bir (kilit ekranı kendini yeniden kurarsa hemen yakalansın); animasyonda her karede
        if (g_animating || now - g_lastTick > 200)
        {
            g_lastTick = now;
            // Kilit ekranını asla çökertme: her hata yutulur (SEH, MinGW'de __try yok; COM hataları HRESULT döner)
            Apply();
        }
    }
    return CallNextHookEx(nullptr, code, wp, lp);
}

BOOL CALLBACK FindCore(HWND h, LPARAM lp)
{
    DWORD pid = 0;
    GetWindowThreadProcessId(h, &pid);
    if (pid != GetCurrentProcessId()) return TRUE;
    wchar_t cls[64] = L"";
    GetClassNameW(h, cls, 64);
    if (wcscmp(cls, L"Windows.UI.Core.CoreWindow") != 0) return TRUE;
    *reinterpret_cast<HWND*>(lp) = h;
    return FALSE;
}

DWORD WINAPI Worker(void*)
{
    // Kilit ekranı penceresini bul, onun iş parçacığına bağlan
    for (int i = 0; i < 600 && !g_hook; ++i)
    {
        HWND found = nullptr;
        EnumWindows(FindCore, reinterpret_cast<LPARAM>(&found));
        if (found)
        {
            DWORD tid = GetWindowThreadProcessId(found, nullptr);
            g_hook = SetWindowsHookExW(WH_GETMESSAGE, GetMsgProc, nullptr, tid);
            if (g_hook) g_ui = found;
        }
        if (!g_hook) Sleep(500);
    }
    // Arayüz boştayken de saniyede bir uyandır (dakika değişince yeniden ortalansın).
    // Kilit açılınca Windows LockApp'i askıya alır: bu iş parçacığı da durur, pil harcamaz.
    while (g_hook)
    {
        if (!IsWindow(g_ui)) break;
        PostMessageW(g_ui, WM_NULL, 0, 0);
        Sleep(g_animating ? 15 : 250);
    }
    return 0;
}

} // namespace

BOOL WINAPI DllMain(HINSTANCE inst, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(inst);
        // Ayar dosyası: DLL'in klasörünün bir üstü (…\MacStyle\lock\settings.ini)
        GetModuleFileNameW(inst, g_settingsPath, MAX_PATH);
        for (int up = 0; up < 2; ++up)
            if (wchar_t* slash = wcsrchr(g_settingsPath, L'\\')) *slash = 0;
        wcscat(g_settingsPath, L"\\settings.ini");
        ReadSettings();
        Log(L"DLL yüklendi, ayar dosyası: %ls", g_settingsPath);
        // Bir kez yüklenir, hiç boşaltılmaz (kanca yordamı hep geçerli kalsın)
        HMODULE self;
        GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_PIN | GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
                           reinterpret_cast<LPCWSTR>(&DllMain), &self);
        if (HANDLE t = CreateThread(nullptr, 0, Worker, nullptr, 0, nullptr)) CloseHandle(t);
    }
    return TRUE;
}
