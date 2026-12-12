cmake_minimum_required(VERSION 3.25)

# The release preset builds the native helpers and publishes the managed
# launcher with its hosted editor. The Loader and components build separately.
#
# Each subdirectory also remains buildable on its own (build-updater.ps1,
# build-installer.ps1 and the GUI injector's csproj configure them directly).
project(WorldOverhaulLauncher LANGUAGES C CXX)

# All generated output stays inside the selected build tree by default.
set(WORLD_OVERHAUL_DEBUG_INJECTOR_OUTPUT_DIR "${CMAKE_BINARY_DIR}/bin" CACHE PATH
    "Output folder for DebugInjector.exe (a per-configuration subfolder is appended)")

include(CTest)
if(BUILD_TESTING)
    find_package(Python3 COMPONENTS Interpreter REQUIRED)
    add_test(NAME LauncherSourceBoundaryTests
        COMMAND "${Python3_EXECUTABLE}" "${CMAKE_CURRENT_SOURCE_DIR}/tools/test_source_boundary.py")
    add_test(NAME LauncherSourceBoundary
        COMMAND "${Python3_EXECUTABLE}" "${CMAKE_CURRENT_SOURCE_DIR}/tools/audit_source_boundary.py"
            --source "${CMAKE_CURRENT_SOURCE_DIR}")
endif()

set(WORLD_OVERHAUL_RELEASE_ROOT "" CACHE PATH "Release destination parent (empty disables packaging)")
set(WORLD_OVERHAUL_RELEASE_ASSET_ROOT "" CACHE PATH "WorldOverhaul runtime with launcher assets")
set(WORLD_OVERHAUL_LAUNCHER_VERSION "" CACHE STRING
    "Release version for the launcher and updater (x.y.z, empty uses the authored launcher baseline)")
if(WORLD_OVERHAUL_RELEASE_ROOT)
    if(NOT WORLD_OVERHAUL_RELEASE_ASSET_ROOT OR NOT CMAKE_CONFIGURATION_TYPES STREQUAL "Release"
       OR INJECTOR_UPDATER_TEST_HOOKS OR INJECTOR_UPDATER_DIAGNOSTICS)
        message(FATAL_ERROR "Use the release preset with launcher assets and the production updater.")
    endif()
    # Resolve once so that the native resource and managed publication agree,
    # including when Release Studio reuses a build directory.
    set(baseline "${CMAKE_CURRENT_SOURCE_DIR}/GuiInjector/distribution/launcher-baseline.json")
    set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS "${baseline}")
    if("${WORLD_OVERHAUL_LAUNCHER_VERSION}" STREQUAL "")
        file(READ "${baseline}" baseline_json)
        string(JSON launcher_version GET "${baseline_json}" version)
    elseif("${WORLD_OVERHAUL_LAUNCHER_VERSION}" MATCHES "^[0-9]+[.][0-9]+[.][0-9]+$")
        set(launcher_version "${WORLD_OVERHAUL_LAUNCHER_VERSION}")
    else()
        message(FATAL_ERROR "WORLD_OVERHAUL_LAUNCHER_VERSION must be x.y.z or empty")
    endif()
    set(WORLD_OVERHAUL_INJECTOR_UPDATER_VERSION "${launcher_version}")
    message(STATUS "WorldOverhaul launcher and updater release version: ${launcher_version}")
endif()

add_subdirectory(debugInjector)
add_subdirectory(InjectorUpdater)
add_subdirectory(GuiInjector/native)
add_subdirectory(GuiInjector/installer)
add_subdirectory(NativeViewer)

if(WORLD_OVERHAUL_RELEASE_ROOT)
    find_program(WO_POWERSHELL NAMES powershell.exe REQUIRED)
    set(helpers worldoverhaul_updater WorldOverhaulDefinitionValidator
        WorldOverhaulCoreValidator WorldOverhaulNativeViewer)
    set_target_properties(${helpers} PROPERTIES RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/native")
    # Recollect assets even when the binaries are already up to date.
    add_custom_target(wo_release
        COMMAND "${WO_POWERSHELL}" -NoProfile -NonInteractive
            -File "${CMAKE_CURRENT_SOURCE_DIR}/GuiInjector/build.ps1" -Configuration "$<CONFIG>"
            -BuildRoot "${CMAKE_BINARY_DIR}" -OutputRoot "${WORLD_OVERHAUL_RELEASE_ROOT}/launcher"
            -CMakeReleaseAssets "${WORLD_OVERHAUL_RELEASE_ASSET_ROOT}" -Version "${launcher_version}"
        DEPENDS ${helpers}
        COMMENT "Publishing the self-contained WorldOverhaul launcher"
        VERBATIM)
endif()
