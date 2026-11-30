// MacStyleTitleBars32.exe <32 bit DLL yolu> <MacStyle süreç kimliği>
//
// 64 bit MacStyle, 32 bit uygulamalara DLL yükleyemez (kanca DLL'i uygulamayla aynı bitlikte olmalı).
// Bu küçük 32 bit yardımcı, 32 bit DLL ile aynı kancaları kurar; MacStyle kapanınca ya da "dur" deyince çıkar.
// Pencere açmaz. Kanca çağrıları için mesaj döngüsü çalıştırır (Windows bunu ister).
#ifndef UNICODE
#define UNICODE
#endif
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>
#include <cwchar>

static BOOL CALLBACK PostAttach(HWND h, LPARAM msg)
{
    PostMessageW(h, (UINT)msg, 0, 0);
    return TRUE;
}

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR, int)
{
    int argc = 0;
    wchar_t** argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    if (!argv || argc < 3) return 1;
    HMODULE dll = LoadLibraryW(argv[1]);
    if (!dll) return 2;
    auto cbt = reinterpret_cast<HOOKPROC>(reinterpret_cast<void*>(GetProcAddress(dll, "CBTProc")));
    auto msg = reinterpret_cast<HOOKPROC>(reinterpret_cast<void*>(GetProcAddress(dll, "GetMsgProc")));
    if (!cbt || !msg) return 3;
    HANDLE parent = OpenProcess(SYNCHRONIZE, FALSE, (DWORD)_wtoi(argv[2]));
    if (!parent) return 4;
    HANDLE stop = CreateEventW(nullptr, TRUE, FALSE, L"Local\\MacStyle.TitleBars.Stop32");
    if (!stop) return 5;

    HHOOK hookCbt = SetWindowsHookExW(WH_CBT, cbt, dll, 0);
    HHOOK hookMsg = SetWindowsHookExW(WH_GETMESSAGE, msg, dll, 0);
    if (!hookCbt) return 6;
    // Açık 32 bit pencereler hemen Mac düğmelerini alsın (geçici mesaj kancası bunu yakalar)
    EnumWindows(PostAttach, (LPARAM)RegisterWindowMessageW(L"MacStyle.TitleBars.Attach"));

    const DWORD transientMs = 3000;
    DWORD started = GetTickCount();
    HANDLE waits[2] = {parent, stop};
    for (;;)
    {
        DWORD timeout = INFINITE;
        if (hookMsg)
        {
            DWORD elapsed = GetTickCount() - started;
            timeout = elapsed >= transientMs ? 0 : transientMs - elapsed;
        }
        DWORD r = MsgWaitForMultipleObjects(2, waits, FALSE, timeout, QS_ALLINPUT);
        if (r == WAIT_OBJECT_0 || r == WAIT_OBJECT_0 + 1) break;  // MacStyle kapandı ya da "dur"
        if (r == WAIT_TIMEOUT) { UnhookWindowsHookEx(hookMsg); hookMsg = nullptr; continue; }
        MSG m;
        while (PeekMessageW(&m, nullptr, 0, 0, PM_REMOVE))
        {
            if (m.message == WM_QUIT) goto done;
            TranslateMessage(&m);
            DispatchMessageW(&m);
        }
    }
done:
    if (hookMsg) UnhookWindowsHookEx(hookMsg);
    UnhookWindowsHookEx(hookCbt);
    return 0;
}
