cmake_minimum_required(VERSION 3.21)
project(WorldOverhaulDefinitionValidator LANGUAGES CXX)
include("${CMAKE_CURRENT_LIST_DIR}/../../NativeSupport/content.cmake")
add_executable(WorldOverhaulDefinitionValidator definition_validator.cpp definition_validator.manifest)
target_link_libraries(WorldOverhaulDefinitionValidator PRIVATE launcher_content)
set_target_properties(WorldOverhaulDefinitionValidator PROPERTIES
    OUTPUT_NAME "WorldOverhaul.DefinitionValidator"
    CXX_STANDARD 20 CXX_STANDARD_REQUIRED YES
    MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
target_link_options(WorldOverhaulDefinitionValidator PRIVATE /OPT:REF)
target_compile_definitions(WorldOverhaulDefinitionValidator PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(WorldOverhaulDefinitionValidator PRIVATE /W4 /permissive-)

add_executable(WorldOverhaulCoreValidator core_catalogue_validator.cpp definition_validator.manifest)
target_link_libraries(WorldOverhaulCoreValidator PRIVATE launcher_construction)
set_target_properties(WorldOverhaulCoreValidator PROPERTIES OUTPUT_NAME "WorldOverhaul.CoreValidator" CXX_STANDARD 20 CXX_STANDARD_REQUIRED YES MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
target_compile_definitions(WorldOverhaulCoreValidator PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(WorldOverhaulCoreValidator PRIVATE /W4 /permissive-)

# Pinned third-party image codec; independent of any mod source checkout.
include(FetchContent)
# All helpers use the static runtime, including the codec library.
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>" CACHE STRING "" FORCE)
set(BUILD_TOOLS OFF CACHE BOOL "" FORCE)
set(BUILD_SAMPLE OFF CACHE BOOL "" FORCE)
set(BUILD_SHARED_LIBS OFF CACHE BOOL "" FORCE)
set(BUILD_DX11 OFF CACHE BOOL "" FORCE)
set(BUILD_DX12 OFF CACHE BOOL "" FORCE)
set(BC_USE_OPENMP OFF CACHE BOOL "" FORCE)
FetchContent_Declare(WorldOverhaulDirectXTex
    GIT_REPOSITORY https://github.com/microsoft/DirectXTex.git
    GIT_TAG cc0e4071273d84ce7160fd4759d5bd726077adb3)
FetchContent_MakeAvailable(WorldOverhaulDirectXTex)

add_executable(WorldOverhaulSurfaceBlueprint surface_blueprint.cpp definition_validator.manifest)
set_target_properties(WorldOverhaulSurfaceBlueprint PROPERTIES OUTPUT_NAME "WorldOverhaul.SurfaceBlueprint" CXX_STANDARD 20 CXX_STANDARD_REQUIRED YES MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
target_link_libraries(WorldOverhaulSurfaceBlueprint PRIVATE DirectXTex)
target_compile_definitions(WorldOverhaulSurfaceBlueprint PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(WorldOverhaulSurfaceBlueprint PRIVATE /W4 /permissive-)
