// MacStyle — macOS tarzı kilit ekranı (Windhawk gerektirmez).
//
// MacStyle, ekran kilitlenince bu DLL'i Windows'un kilit ekranı uygulamasına (LockApp.exe) yükler.
// DLL kilit ekranının arayüz iş parçacığına bağlanır ve saniyede bir:
//   • saati ve tarihi bulur (adıyla: Time/TimeText, Date/DateText; bulamazsa en büyük "12:34" yazısı),
//   • tarihi üste, büyük saati altına, ikisini ekranın ortasına taşır (yerleşime dokunmadan, kaydırarak),
//   • yazıları yarı kalın, hafif saydam beyaz yapar,
//   • widget'ları, durum simgelerini, resim bilgisini ve karartmayı gizler.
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

bool LooksLikeTime(const wchar_t* t)
{
    const wchar_t* colon = wcschr(t, L':');
    return colon && colon > t && iswdigit(colon[-1]) && iswdigit(colon[1]);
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

void ReleaseAll()
{
    if (g_clock) { g_clock->Release(); g_clock = nullptr; }
    if (g_date) { g_date->Release(); g_date = nullptr; }
    if (g_clockMove) { g_clockMove->Release(); g_clockMove = nullptr; }
    if (g_dateMove) { g_dateMove->Release(); g_dateMove = nullptr; }
    g_lastText[0] = 0;
    g_lastW = g_lastH = 0;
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
                    ui->put_Visibility(1 /*Collapsed*/);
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

    double top = H * 0.09;
    double dateH = 0;
    if (g_date && g_dateMove)
    {
        Point at = PositionOf(g_date, rootUi);
        Size sz = DesiredOf(g_date);
        dateH = sz.Height;
        g_dateMove->put_X(W / 2 - sz.Width / 2 - at.X);
        g_dateMove->put_Y(top - at.Y);
    }
    Point at = PositionOf(g_clock, rootUi);
    Size sz = DesiredOf(g_clock);
    double clockTop = top + dateH - sz.Height * 0.12; // rakamların üst boşluğu kadar yukarı
    g_clockMove->put_X(W / 2 - sz.Width / 2 - at.X);
    g_clockMove->put_Y(clockTop - at.Y);
}

void Apply()
{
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
        if (!g_clock) return;
        double size = H * 0.125;
        StyleText(g_clock, size, 0.92);
        g_clockMove = NewMove();
        if (g_clockMove) Attach(g_clock, g_clockMove);
        if (g_date)
        {
            StyleText(g_date, size * 0.21 < 18 ? 18 : size * 0.21, 0.88);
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

    // Dakika ya da ekran boyutu değişince yeniden ortala
    wchar_t text[256] = {};
    {
        HStr t, d;
        g_clock->get_Text(&t.h);
        if (g_date) g_date->get_Text(&d.h);
        swprintf(text, 256, L"%ls|%ls", t.c(), g_date ? d.c() : L"");
    }
    if (wcscmp(text, g_lastText) != 0 || W != g_lastW || H != g_lastH)
    {
        wcsncpy(g_lastText, text, 255);
        g_lastW = W;
        g_lastH = H;
        Position(rootUi.p, W, H);
    }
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
        if (now - g_lastTick > 1000)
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
        Sleep(1000);
    }
    return 0;
}

} // namespace

BOOL WINAPI DllMain(HINSTANCE inst, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        DisableThreadLibraryCalls(inst);
        // Bir kez yüklenir, hiç boşaltılmaz (kanca yordamı hep geçerli kalsın)
        HMODULE self;
        GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_PIN | GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
                           reinterpret_cast<LPCWSTR>(&DllMain), &self);
        if (HANDLE t = CreateThread(nullptr, 0, Worker, nullptr, 0, nullptr)) CloseHandle(t);
    }
    return TRUE;
}
