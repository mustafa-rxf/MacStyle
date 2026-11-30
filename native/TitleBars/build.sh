#!/bin/sh
# MinGW ile (Linux ya da Windows'ta MSYS2): MacStyle/Native/MacStyleTitleBars.dll üretir.
set -e
cd "$(dirname "$0")"
mkdir -p ../../MacStyle/Native
x86_64-w64-mingw32-g++ -std=c++17 -O2 -shared -municode -DUNICODE -D_UNICODE -D_WIN32_WINNT=0x0A00 -DWINVER=0x0A00 \
  -static -static-libgcc -static-libstdc++ -s -Wall -Wextra -Wno-unused-parameter \
  -o ../../MacStyle/Native/MacStyleTitleBars.dll titlebars.cpp \
  -luser32 -lgdi32 -lgdiplus -lcomctl32 -luxtheme -ldwmapi
echo "OK: MacStyle/Native/MacStyleTitleBars.dll"
