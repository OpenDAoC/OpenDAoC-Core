cmake_minimum_required(VERSION 3.21)

project(blackthorn_btui_ingame LANGUAGES C CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
if(MSVC)
    # CEF's binary distribution and wrapper use the static MSVC runtime.
    # Keep every library in this native project on the same runtime so the
    # shared-surface code can link into both the CEF host and injected bridge.
    set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()

option(BTUI_CHAT_PROFILE "Enable local chat allocation/frame profiling (never ship)" OFF)
option(BTUI_BUILD_BRIDGE "Build the x86 D3D9 bridge and Windows support tools" ON)
option(BTUI_BUILD_CEF_HOST "Build the CEF off-screen host" OFF)
set(BTUI_CEF_ROOT "" CACHE PATH "Path to a matching CEF binary distribution")

add_library(btui_shared_surface STATIC
    src/shared_surface.cpp
    src/window_registry.cpp
)
target_include_directories(btui_shared_surface PUBLIC include)
target_compile_definitions(btui_shared_surface PRIVATE
    $<$<PLATFORM_ID:Windows>:WIN32_LEAN_AND_MEAN;NOMINMAX;UNICODE;_UNICODE>
)
if(MSVC)
    target_compile_options(btui_shared_surface PRIVATE /W4 /permissive- /EHsc)
else()
    target_compile_options(btui_shared_surface PRIVATE -Wall -Wextra -Wpedantic)
endif()

add_executable(btui_mock_host src/mock_host.cpp)
target_link_libraries(btui_mock_host PRIVATE btui_shared_surface)

add_executable(btui_surface_probe src/surface_probe.cpp)
target_link_libraries(btui_surface_probe PRIVATE btui_shared_surface)

add_executable(btui_registry_probe src/registry_probe.cpp)
target_link_libraries(btui_registry_probe PRIVATE btui_shared_surface)
add_executable(btui_window_control src/window_control.cpp)
target_link_libraries(btui_window_control PRIVATE btui_shared_surface)
set_target_properties(btui_mock_host btui_surface_probe btui_registry_probe btui_window_control PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/bin"
)

if(WIN32)
    add_library(btui_window_policy SHARED src/window_policy_win.cpp)
    target_compile_definitions(btui_window_policy PRIVATE
        WIN32_LEAN_AND_MEAN NOMINMAX UNICODE _UNICODE
    )
    target_link_libraries(btui_window_policy PRIVATE user32 comctl32)
    set_target_properties(btui_window_policy PROPERTIES
        RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/bin"
    )
endif()

include(CTest)
if(BUILD_TESTING)
    add_executable(btui_fixed_pointer_map_tests tests/fixed_pointer_map_tests.cpp)
    target_include_directories(btui_fixed_pointer_map_tests PRIVATE include)
    add_test(NAME btui_fixed_pointer_map_tests COMMAND btui_fixed_pointer_map_tests)
    add_executable(btui_protocol_tests tests/protocol_tests.cpp)
    target_link_libraries(btui_protocol_tests PRIVATE btui_shared_surface)
    add_test(NAME btui_protocol_tests COMMAND btui_protocol_tests)

    add_executable(btui_keyboard_capture_policy_tests
        tests/keyboard_capture_policy_tests.cpp)
    target_include_directories(btui_keyboard_capture_policy_tests PRIVATE include)
    add_test(NAME btui_keyboard_capture_policy_tests
        COMMAND btui_keyboard_capture_policy_tests)

    add_executable(btui_input_repair_policy_tests
        tests/input_repair_policy_tests.cpp)
    target_include_directories(btui_input_repair_policy_tests PRIVATE include)
    add_test(NAME btui_input_repair_policy_tests
        COMMAND btui_input_repair_policy_tests)

    add_executable(btui_clipboard_paste_policy_tests
        tests/clipboard_paste_policy_tests.cpp)
    target_include_directories(btui_clipboard_paste_policy_tests PRIVATE include)
    add_test(NAME btui_clipboard_paste_policy_tests
        COMMAND btui_clipboard_paste_policy_tests)

    add_executable(btmod_patch_registry_tests tests/btmod_patch_registry_tests.cpp)
    target_include_directories(btmod_patch_registry_tests PRIVATE include)
    add_test(NAME btmod_patch_registry_tests COMMAND btmod_patch_registry_tests)

    add_executable(btmod_quickchat_config_tests tests/btmod_quickchat_config_tests.cpp)
    target_include_directories(btmod_quickchat_config_tests PRIVATE include)
    add_test(NAME btmod_quickchat_config_tests COMMAND btmod_quickchat_config_tests)

    add_executable(btmod_crash_report_tests tests/btmod_crash_report_tests.cpp)
    target_include_directories(btmod_crash_report_tests PRIVATE include)
    add_test(NAME btmod_crash_report_tests COMMAND btmod_crash_report_tests)

    add_executable(btui_edge_hit_mask_tests tests/edge_hit_mask_tests.cpp)
    target_include_directories(btui_edge_hit_mask_tests PRIVATE include)
    add_test(NAME btui_edge_hit_mask_tests COMMAND btui_edge_hit_mask_tests)

    add_executable(btui_tooltip_placement_tests tests/tooltip_placement_tests.cpp)
    target_include_directories(btui_tooltip_placement_tests PRIVATE include)
    add_test(NAME btui_tooltip_placement_tests COMMAND btui_tooltip_placement_tests)

    # Some Windows packaging jobs build the protocol test target explicitly
    # instead of building ALL_BUILD, then run CTest over the configured test
    # list. Keep that existing entry point responsible for every native unit
    # test so a newly added test cannot be registered but left unbuilt.
    add_dependencies(btui_protocol_tests
        btui_fixed_pointer_map_tests
        btui_edge_hit_mask_tests
        btui_keyboard_capture_policy_tests
        btui_input_repair_policy_tests
        btui_clipboard_paste_policy_tests
        btui_tooltip_placement_tests
        btmod_patch_registry_tests
        btmod_quickchat_config_tests
        btmod_crash_report_tests)
endif()

if(WIN32 AND BTUI_BUILD_BRIDGE)
    if(NOT CMAKE_SIZEOF_VOID_P EQUAL 4)
        message(FATAL_ERROR
            "game1127.dll is 32-bit. Configure with -A Win32, or set "
            "-DBTUI_BUILD_BRIDGE=OFF to build only the portable host/tests.")
    endif()

    include(FetchContent)
    set(BUILD_SHARED_LIBS OFF CACHE BOOL "Build static native dependencies" FORCE)
    FetchContent_Declare(
        minhook
        GIT_REPOSITORY https://github.com/TsudaKageyu/minhook.git
        GIT_TAG v1.3.4
        GIT_SHALLOW TRUE
    )
    FetchContent_MakeAvailable(minhook)

    add_library(btui_game_bridge SHARED src/bridge_win.cpp)
    if(BTUI_CHAT_PROFILE)
        target_sources(btui_game_bridge PRIVATE src/chat_profile_win.cpp)
        target_compile_definitions(btui_game_bridge PRIVATE BTUI_CHAT_PROFILE)
    endif()
    target_compile_definitions(btui_game_bridge PRIVATE
        WIN32_LEAN_AND_MEAN NOMINMAX UNICODE _UNICODE
    )
    target_link_libraries(btui_game_bridge PRIVATE
        btui_shared_surface minhook d3d9 dxguid user32
    )

    # btmod: the shared runtime-modding core feature DLLs patch game1127 through
    # (symbol table, byte-checked transactional patches, cross-DLL claims).
    # See docs/runtime-btmod-core.md.
    add_library(btmod_core STATIC
        src/btmod/game_win.cpp
        src/btmod/patch_win.cpp
        src/btmod/ui_win.cpp
        src/btmod/inspector_win.cpp
        src/btmod/overlay_win.cpp
        src/btmod/quickchat_win.cpp
        src/btmod/chat_win.cpp
        src/btmod/tree_menu_win.cpp
        src/btmod/stability_win.cpp
        src/btmod/d3d_queue_win.cpp
        src/btmod/weather_win.cpp
        src/btmod/weather_audio_win.cpp
        src/btmod/trees_win.cpp
        src/btmod/water_win.cpp
        src/btmod/monster_corpse_win.cpp
        src/btmod/probe_win.cpp
        src/btmod/crash_report_win.cpp
    )
    include(cmake/WeatherShaders.cmake)
    target_include_directories(btmod_core PUBLIC include)
    target_compile_definitions(btmod_core PRIVATE
        WIN32_LEAN_AND_MEAN NOMINMAX UNICODE _UNICODE
    )
    target_link_libraries(btmod_core PUBLIC minhook d3d9 user32 gdi32 comctl32 winmm synchronization psapi)

    # Launcher runtime patches: the resizable Stats panel and the character
    # select patch (fitted layout, rested bars). Shipped in the in-game UI
    # runtime and loaded by the launcher's startup patch, not by the client
    # (docs/runtime-stats-panel-scale.md, docs/runtime-character-select.md).
    add_library(btui_stats_panel SHARED
        src/stats_panel_main_win.cpp
        src/character_select_win.cpp
        src/character_screen_win.cpp
        src/character_creation_win.cpp
        src/character_select_text_win.cpp
        src/character_select_art_win.cpp
        src/character_select_art.rc
        src/stats_window_scale_win.cpp
        src/stats_window_text_win.cpp
        src/stats_window_fonts_win.cpp
        src/legacy_icons_win.cpp
    )
    target_include_directories(btui_stats_panel PRIVATE include)
    target_compile_definitions(btui_stats_panel PRIVATE
        WIN32_LEAN_AND_MEAN NOMINMAX UNICODE _UNICODE
    )
    target_link_libraries(btui_stats_panel PRIVATE btmod_core minhook d3d9 user32 gdi32)

    add_executable(btui_bridge_injector src/injector_win.cpp)
    target_compile_definitions(btui_bridge_injector PRIVATE
        WIN32_LEAN_AND_MEAN NOMINMAX UNICODE _UNICODE
    )
    target_link_libraries(btui_bridge_injector PRIVATE user32)

    add_executable(btui_game_launcher src/game_launcher_win.cpp)
    target_compile_definitions(btui_game_launcher PRIVATE
        WIN32_LEAN_AND_MEAN NOMINMAX UNICODE _UNICODE
    )

    add_executable(btui_game_patcher src/game_patcher_win.cpp)
    target_compile_definitions(btui_game_patcher PRIVATE
        WIN32_LEAN_AND_MEAN NOMINMAX UNICODE _UNICODE
    )
    target_link_libraries(btui_game_patcher PRIVATE bcrypt)

    set_target_properties(btui_game_bridge btui_stats_panel btui_bridge_injector btui_game_launcher btui_game_patcher PROPERTIES
        RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/bin"
    )
endif()

if(BTUI_BUILD_CEF_HOST)
    if(NOT BTUI_CEF_ROOT)
        message(FATAL_ERROR "BTUI_CEF_ROOT is required when BTUI_BUILD_CEF_HOST=ON")
    endif()

    set(CEF_ROOT "${BTUI_CEF_ROOT}")
    list(APPEND CMAKE_MODULE_PATH "${CEF_ROOT}/cmake")
    find_package(CEF REQUIRED)
    ADD_LOGICAL_TARGET("libcef_lib" "${CEF_LIB_DEBUG}" "${CEF_LIB_RELEASE}")
    add_subdirectory("${CEF_LIBCEF_DLL_WRAPPER_PATH}" libcef_dll_wrapper)

    add_executable(btui_cef_host src/cef_host.cpp)
    target_include_directories(btui_cef_host PRIVATE "${CEF_ROOT}")
    target_link_libraries(btui_cef_host PRIVATE
        btui_shared_surface libcef_lib libcef_dll_wrapper ${CEF_STANDARD_LIBS}
    )
    if(WIN32)
        target_link_libraries(btui_cef_host PRIVATE shell32)
    endif()
    SET_EXECUTABLE_TARGET_PROPERTIES(btui_cef_host)
    set_target_properties(btui_cef_host PROPERTIES
        RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/bin"
    )
    # An existing CEF process can hold runtime DLLs open. Do not attempt to
    # overwrite identical files on every development build.
    set(BTUI_CEF_COPY_COMMAND copy_directory)
    if(CMAKE_VERSION VERSION_GREATER_EQUAL "3.26")
        set(BTUI_CEF_COPY_COMMAND copy_directory_if_different)
    endif()
    add_custom_command(TARGET btui_cef_host POST_BUILD
        COMMAND ${CMAKE_COMMAND} -E ${BTUI_CEF_COPY_COMMAND}
            "${CEF_ROOT}/Release" "$<TARGET_FILE_DIR:btui_cef_host>"
        COMMAND ${CMAKE_COMMAND} -E ${BTUI_CEF_COPY_COMMAND}
            "${CEF_ROOT}/Resources" "$<TARGET_FILE_DIR:btui_cef_host>"
        COMMENT "Copying CEF runtime binaries and resources"
    )
endif()
