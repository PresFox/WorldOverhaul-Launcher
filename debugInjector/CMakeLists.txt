add_executable(DebugInjector debug_injector.cpp)
target_compile_definitions(DebugInjector PRIVATE
    UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(DebugInjector PRIVATE /W4 /permissive-)
# C++20 was previously inherited from the mod's top-level CMakeLists.
set_target_properties(DebugInjector PROPERTIES
    CXX_STANDARD 20
    CXX_STANDARD_REQUIRED ON
    CXX_EXTENSIONS OFF
    RUNTIME_OUTPUT_DIRECTORY "${WORLD_OVERHAUL_DEBUG_INJECTOR_OUTPUT_DIR}")
