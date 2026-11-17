# Builds btkey.dll: a carrier for the code patch_game_dll.py copies into game1127.dll.
#   cmake -S . -B build -A Win32
#   cmake --build build --config Release
cmake_minimum_required(VERSION 3.20)
project(btkey C)

if(NOT CMAKE_SIZEOF_VOID_P EQUAL 4)
    message(FATAL_ERROR "game1127.dll is 32-bit. Configure with -A Win32.")
endif()

add_library(btkey SHARED btkey.c)
# No CRT, no stack cookie, nothing the game does not already have.
target_compile_options(btkey PRIVATE /O1 /Oi- /GS- /Zl /W4)
string(REPLACE "/RTC1" "" CMAKE_C_FLAGS_DEBUG "${CMAKE_C_FLAGS_DEBUG}")
# One section holding code and constants; relocations stay so the patcher can rebase it.
target_link_options(btkey PRIVATE
    /NODEFAULTLIB /NOENTRY /INCREMENTAL:NO /DEBUG:NONE /MANIFEST:NO
    /MERGE:.rdata=.text /DYNAMICBASE)
