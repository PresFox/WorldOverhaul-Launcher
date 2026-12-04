cmake_minimum_required(VERSION 3.25)

# Native parts of the launcher collection: DebugInjector, the injector updater,
# the GUI injector's definition validator and the MSI installer actions.
# The GUI injector and BuildingEditor themselves are .NET projects built by
# their own build.ps1 scripts. The mod (Loader, components, package) is built
# separately and is never a launcher build input.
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

add_subdirectory(debugInjector)
add_subdirectory(InjectorUpdater)
add_subdirectory(GuiInjector/native)
add_subdirectory(GuiInjector/installer)
add_subdirectory(NativeViewer)
