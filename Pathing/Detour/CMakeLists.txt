cmake_minimum_required(VERSION 3.0...4.1)
project(Detour)

file(GLOB SOURCES Source/*.cpp)
file(GLOB HEADERS Include/*.h Include/*.hpp)

source_group("Source Files" FILES ${SOURCES})
source_group("Header Files" FILES ${HEADERS})

source_group("Detour\\Source" REGULAR_EXPRESSION "Source/Detour.*\\.cpp")
source_group("Detour\\Include" REGULAR_EXPRESSION "Include/Detour.*\\.(h|hpp)")

option(RECASTNAVIGATION_DT_POLYREF64 "Use 64-bit polyrefs" ON)

add_library(Detour SHARED ${SOURCES} ${HEADERS})

if(CMAKE_SYSTEM_NAME STREQUAL "Linux")
    # An unresolved internal C++ symbol must fail the build, not crash dotnet
    # later when its lazily-bound pathfinding call first executes.
    set_property(TARGET Detour APPEND_STRING PROPERTY LINK_FLAGS " -Wl,-z,defs")
endif()

option(DETOUR_BUILD_CONNECTIVITY_TESTS "Build native connectivity regression tests" OFF)
if(DETOUR_BUILD_CONNECTIVITY_TESTS)
    enable_testing()
    if(CMAKE_SYSTEM_NAME STREQUAL "Linux")
        # Exercise the deployed shared library, including its external symbols.
        add_executable(DetourConnectivityTests Test/ConnectivityTests.cpp)
        target_link_libraries(DetourConnectivityTests PRIVATE Detour)
        add_executable(DetourQueryFilterTests Test/QueryFilterLinkageTests.cpp)
        target_link_libraries(DetourQueryFilterTests PRIVATE Detour)
        add_test(NAME DetourQueryFilter COMMAND DetourQueryFilterTests)
    else()
        add_executable(DetourConnectivityTests Test/ConnectivityTests.cpp ${SOURCES})
        target_include_directories(DetourConnectivityTests PRIVATE Include)
        if(RECASTNAVIGATION_DT_POLYREF64)
            target_compile_definitions(DetourConnectivityTests PRIVATE DT_POLYREF64)
        endif()
    endif()
    add_test(NAME DetourConnectivity COMMAND DetourConnectivityTests)
endif()

add_library(RecastNavigation::Detour ALIAS Detour)
set_target_properties(Detour PROPERTIES DEBUG_POSTFIX -d)

set(Detour_INCLUDE_DIR "${CMAKE_CURRENT_SOURCE_DIR}/Include")

if(RECASTNAVIGATION_DT_POLYREF64)
    target_compile_definitions(Detour PUBLIC DT_POLYREF64)
endif()

if(RECASTNAVIGATION_DT_VIRTUAL_QUERYFILTER)
    target_compile_definitions(Detour PUBLIC DT_VIRTUAL_QUERYFILTER)
endif()

target_include_directories(Detour PUBLIC
    "$<BUILD_INTERFACE:${Detour_INCLUDE_DIR}>"
)

set_target_properties(Detour PROPERTIES
        SOVERSION ${SOVERSION}
        VERSION ${LIB_VERSION}
        PREFIX ""
        COMPILE_PDB_OUTPUT_DIRECTORY .
        COMPILE_PDB_NAME "Detour-d"
        )

install(TARGETS Detour
        EXPORT recastnavigation-targets
        RUNTIME DESTINATION ${CMAKE_INSTALL_BINDIR}
        ARCHIVE DESTINATION ${CMAKE_INSTALL_LIBDIR}
        LIBRARY DESTINATION ${CMAKE_INSTALL_LIBDIR} COMPONENT library
        INCLUDES DESTINATION ${CMAKE_INSTALL_INCLUDEDIR} ${CMAKE_INSTALL_INCLUDEDIR}/recastnavigation
        )

install(FILES ${HEADERS} DESTINATION
    ${CMAKE_INSTALL_INCLUDEDIR}/recastnavigation)

if(MSVC)
    install(FILES "$<TARGET_FILE_DIR:Detour>/Detour-d.pdb" CONFIGURATIONS "Debug" DESTINATION "lib" OPTIONAL)
endif()
