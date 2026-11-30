#!/bin/sh
# MinGW ile: MacStyle/Native/MacStyleLock.dll (kilit ekranına yüklenen 64 bit DLL).
# xaml_abi.h, native/gen ile Windows.winmd'den üretilir (bkz. README orada).
set -e
cd "$(dirname "$0")"
mkdir -p ../../MacStyle/Native
x86_64-w64-mingw32-g++ -std=c++17 -O2 -shared -municode -DUNICODE -D_UNICODE -D_WIN32_WINNT=0x0A00 -DWINVER=0x0A00 \
  -static -static-libgcc -static-libstdc++ -s -Wall -Wextra -Wno-unused-parameter \
  -o ../../MacStyle/Native/MacStyleLock.dll lockscreen.cpp -lruntimeobject -luser32 -luuid
echo "OK: MacStyle/Native/MacStyleLock.dll"
