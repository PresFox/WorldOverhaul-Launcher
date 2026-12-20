# Injector updater (standalone native executable)
#
# Deliberately independent of the launcher/loader build: it is a small static
# executable with no dependency on the shipped `include/` runtime, so it can be
# downloaded and run before the launcher closes.
cmake_minimum_required(VERSION 3.21)
project(WorldOverhaulInjectorUpdater LANGUAGES CXX RC)
option(INJECTOR_UPDATER_DIAGNOSTICS "Enable detailed updater diagnostic file logging" OFF)

set(WORLD_OVERHAUL_INJECTOR_UPDATER_VERSION "" CACHE STRING
    "worldoverhaul_updater.exe version (major.minor.patch[.revision]); empty keeps the authored resource")
option(INJECTOR_UPDATER_TEST_HOOKS
    "Compile hidden deterministic interruption hooks used only by the automated process tests" OFF)

# Launcher-owned helper; no mod checkout is needed to stamp the updater.
include("${CMAKE_CURRENT_SOURCE_DIR}/../cmake/version_resource.cmake")

set(_updater_sources
    src/main.cpp
    src/json.cpp
    src/log.cpp
    src/util.cpp
    src/manifest.cpp
    src/proton_shortcut.cpp
    src/settings.cpp
    src/compare.cpp
    src/transaction.cpp
    src/self_test.cpp
    src/updater.cpp)

world_overhaul_version_resource(
    "${CMAKE_CURRENT_SOURCE_DIR}/src/updater.rc"
    "${WORLD_OVERHAUL_INJECTOR_UPDATER_VERSION}"
    _updater_rc)

add_executable(worldoverhaul_updater ${_updater_sources} "${_updater_rc}")
target_compile_definitions(worldoverhaul_updater PRIVATE
    UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(worldoverhaul_updater PRIVATE /W4 /permissive-)
target_compile_features(worldoverhaul_updater PRIVATE cxx_std_20)
if(INJECTOR_UPDATER_DIAGNOSTICS)
    target_compile_definitions(worldoverhaul_updater PRIVATE INJECTOR_UPDATER_DIAGNOSTICS=1)
endif()
set_target_properties(worldoverhaul_updater PROPERTIES
    OUTPUT_NAME "worldoverhaul_updater"
    MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
target_link_libraries(worldoverhaul_updater PRIVATE bcrypt shell32)

if(INJECTOR_UPDATER_TEST_HOOKS)
    target_compile_definitions(worldoverhaul_updater PRIVATE INJECTOR_UPDATER_TEST_HOOKS=1)
    # A fake launcher used by the process tests: the tests copy it next to the
    # fixture install root as worldOverhaul.exe so parent identity, parent-exit
    # waiting and restart can all be exercised without the game or launcher.
    add_executable(updater_test_parent tests/test_parent.cpp)
    target_compile_definitions(updater_test_parent PRIVATE
        UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
    target_compile_options(updater_test_parent PRIVATE /W4 /permissive-)
    target_compile_features(updater_test_parent PRIVATE cxx_std_20)
    set_target_properties(updater_test_parent PROPERTIES
        OUTPUT_NAME "updater_test_parent"
        MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()

enable_testing()
add_test(NAME InjectorUpdaterSelfTest COMMAND worldoverhaul_updater --self-test)
