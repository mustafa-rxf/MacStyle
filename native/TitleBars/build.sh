#!/bin/sh
# MinGW ile (Linux ya da Windows'ta MSYS2). Üretir:
#   MacStyle/Native/MacStyleTitleBars.dll      64 bit uygulamalar için
#   MacStyle/Native/MacStyleTitleBars32.dll    32 bit uygulamalar için
#   MacStyle/Native/MacStyleTitleBars32.exe    32 bit kancayı kuran yardımcı
set -e
cd "$(dirname "$0")"
OUT=../../MacStyle/Native
mkdir -p "$OUT"
FLAGS="-std=c++17 -O2 -municode -DUNICODE -D_UNICODE -D_WIN32_WINNT=0x0A00 -DWINVER=0x0A00 -static -static-libgcc -static-libstdc++ -s -Wall -Wextra -Wno-unused-parameter"
LIBS="-luser32 -lgdi32 -lgdiplus -lcomctl32 -luxtheme -ldwmapi"
x86_64-w64-mingw32-g++ $FLAGS -shared -o "$OUT/MacStyleTitleBars.dll" titlebars.cpp $LIBS
# 32 bit: stdcall dışa aktarımlar süslemesiz adla (CBTProc, GetMsgProc)
i686-w64-mingw32-g++ $FLAGS -shared -Wl,--kill-at -o "$OUT/MacStyleTitleBars32.dll" titlebars.cpp $LIBS
i686-w64-mingw32-g++ $FLAGS -mwindows -o "$OUT/MacStyleTitleBars32.exe" host32.cpp -luser32 -lshell32
echo "OK: $OUT"
