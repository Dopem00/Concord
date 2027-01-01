cmake_minimum_required(VERSION 3.21)

# One version for Concord and the companion: Concord's own (src\Concord\Concord.csproj <Version>). The DLL carries it
# in SKSEPlugin_Version and status.json; `concord companion check` compares it with Concord's.
file(READ "${CMAKE_CURRENT_SOURCE_DIR}/../src/Concord/Concord.csproj" CONCORD_CSPROJ)
string(REGEX MATCH "<Version>([0-9]+\\.[0-9]+\\.[0-9]+)</Version>" _ "${CONCORD_CSPROJ}")
if(NOT CMAKE_MATCH_1)
    message(FATAL_ERROR "no <Version>x.y.z</Version> in src/Concord/Concord.csproj")
endif()
project(ConcordCompanion VERSION ${CMAKE_MATCH_1} LANGUAGES CXX)

# The source hash: the version stays the same between releases, so the DLL also carries a hash of the files it is built
# from, and `concord companion check` / `setup` / `live status` compare it with the repository's (CompanionPackage.SourceHash
# computes the same: CMakeLists.txt, PCH.h, vcpkg.json, src/**, include/**, sorted by "/" path; per file SHA-256 of the
# text with CRLF as LF; the hash of "path\nfilehash\n" for every file). Any change to these files re-runs configure.
file(GLOB_RECURSE COMPANION_SOURCE_FILES RELATIVE "${CMAKE_CURRENT_SOURCE_DIR}" CONFIGURE_DEPENDS
    "${CMAKE_CURRENT_SOURCE_DIR}/src/*" "${CMAKE_CURRENT_SOURCE_DIR}/include/*")
list(APPEND COMPANION_SOURCE_FILES CMakeLists.txt PCH.h vcpkg.json)
list(SORT COMPANION_SOURCE_FILES)
set(_manifest "")
foreach(_f IN LISTS COMPANION_SOURCE_FILES)
    file(READ "${CMAKE_CURRENT_SOURCE_DIR}/${_f}" _text)
    string(REPLACE "\r\n" "\n" _text "${_text}")
    string(SHA256 _h "${_text}")
    string(APPEND _manifest "${_f}\n${_h}\n")
    set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS "${CMAKE_CURRENT_SOURCE_DIR}/${_f}")
endforeach()
string(SHA256 COMPANION_SOURCE_HASH "${_manifest}")
message(STATUS "Concord Companion source ${COMPANION_SOURCE_HASH}")

# Built with VS 2022 + Ninja + vcpkg in manifest mode (triplet x64-windows-static), from a clean build folder:
# tools\package-companion.ps1 runs your own build driver for that (see its header) and packs
# release\ConcordCompanion-<version>.zip (the MO2 archive, checked by `concord companion check`). Nothing is copied into
# the game; the archive goes into a NEW profile.
# GPL-3.0-or-later like Concord (CommonLib and MCM Bridge's header are GPL-3.0); published with Concord, source and all.

# CommonLibVR (alandtse, ng branch): -DCOMMONLIB_PATH=<checkout>, else the COMMONLIB_PATH environment variable, else
# CommonLibVR in the build root package-companion.ps1 uses (CONCORD_BUILD_ROOT, else a "Build" folder beside this repository).
if(DEFINED ENV{COMMONLIB_PATH})
    set(_commonlib "$ENV{COMMONLIB_PATH}")
elseif(DEFINED ENV{CONCORD_BUILD_ROOT})
    set(_commonlib "$ENV{CONCORD_BUILD_ROOT}/CommonLibVR")
else()
    get_filename_component(_commonlib "${CMAKE_CURRENT_SOURCE_DIR}/../../Build/CommonLibVR" ABSOLUTE)
endif()
file(TO_CMAKE_PATH "${_commonlib}" _commonlib)
set(COMMONLIB_PATH "${_commonlib}" CACHE PATH "alandtse CommonLibVR (ng branch) checkout")

set(BUILD_TESTS OFF CACHE BOOL "" FORCE)
set(VCPKG_TARGET_TRIPLET "x64-windows-static" CACHE STRING "")
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>" CACHE STRING "" FORCE)

# Keep the builder's paths out of the DLL (CommonLib's log and assert macros bake __FILE__ in). Must come before
# add_subdirectory to reach CommonLib's own translation units.
if(MSVC)
    add_compile_options("/d1trimfile:${CMAKE_CURRENT_SOURCE_DIR}/" "/d1trimfile:${COMMONLIB_PATH}/")
endif()

if(NOT EXISTS "${COMMONLIB_PATH}/CMakeLists.txt")
    message(FATAL_ERROR "CommonLibVR is missing at ${COMMONLIB_PATH} (git clone https://github.com/alandtse/CommonLibVR.git --branch ng --recursive)")
endif()

# CommonLib expects the consuming project to find rapidcsv before add_subdirectory.
find_path(RAPIDCSV_INCLUDE_DIRS NAMES rapidcsv.h PATH_SUFFIXES rapidcsv REQUIRED)

add_subdirectory(${COMMONLIB_PATH} CommonLibSSE EXCLUDE_FROM_ALL)

find_package(nlohmann_json CONFIG REQUIRED)
find_package(spdlog CONFIG REQUIRED)

set(SOURCES
    src/Plugin.cpp
    src/Host.cpp
    src/OwnHost.cpp
    src/Jobs.cpp
)

# add_commonlibsse_plugin, not add_library(SHARED): it writes the version data SKSE needs to load the DLL at all.
# Defaults: Address Library + structure independent, like the other rebuilds that load on 1.7.104.
include("${COMMONLIB_PATH}/cmake/CommonLibSSE.cmake")
add_commonlibsse_plugin(${PROJECT_NAME} AUTHOR "Concord" SOURCES ${SOURCES} ${CMAKE_CURRENT_SOURCE_DIR}/PCH.h)

target_compile_features(${PROJECT_NAME} PRIVATE cxx_std_23)
target_precompile_headers(${PROJECT_NAME} PRIVATE PCH.h)

target_include_directories(${PROJECT_NAME} PRIVATE
    ${CMAKE_CURRENT_SOURCE_DIR}
    ${CMAKE_CURRENT_SOURCE_DIR}/include
    ${CMAKE_CURRENT_SOURCE_DIR}/src
)

target_link_libraries(${PROJECT_NAME} PRIVATE
    CommonLibSSE::CommonLibSSE
    nlohmann_json::nlohmann_json
    spdlog::spdlog
)

target_compile_definitions(${PROJECT_NAME} PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX
    CONCORD_COMPANION_VERSION="${PROJECT_VERSION}" CONCORD_COMPANION_SOURCE="${COMPANION_SOURCE_HASH}")

if(MSVC)
    target_compile_options(${PROJECT_NAME} PRIVATE /W4 /permissive- /Zc:preprocessor /utf-8)
endif()
