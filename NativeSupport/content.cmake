# Launcher-owned catalogue/definition readers. This can be included by each
# independently configured helper project or by the aggregate launcher build.
if(TARGET launcher_content)
  return()
endif()
set(_launcher_content_root "${CMAKE_CURRENT_LIST_DIR}")
add_library(launcher_content STATIC
  "${_launcher_content_root}/infrastructure/registry/infrastructure_registry.cpp"
  "${_launcher_content_root}/infrastructure/registry/assets/catalogue_asset_registry.cpp")
target_include_directories(launcher_content PUBLIC "${_launcher_content_root}/infrastructure")
target_compile_features(launcher_content PUBLIC cxx_std_20)
target_compile_definitions(launcher_content PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(launcher_content PRIVATE /Gy /utf-8)
set_target_properties(launcher_content PROPERTIES
  MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

add_library(launcher_construction STATIC
  "${_launcher_content_root}/core/construction_registry.cpp"
  "${_launcher_content_root}/core/persistent_ledger.cpp")
target_include_directories(launcher_construction PUBLIC "${_launcher_content_root}/core")
target_compile_features(launcher_construction PUBLIC cxx_std_20)
target_compile_definitions(launcher_construction PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(launcher_construction PRIVATE /Gy /utf-8)
set_target_properties(launcher_construction PROPERTIES
  MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
