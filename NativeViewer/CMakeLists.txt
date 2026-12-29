cmake_minimum_required(VERSION 3.25)
project(WorldOverhaulNativeViewer LANGUAGES C CXX)
if(NOT WIN32 OR NOT CMAKE_SIZEOF_VOID_P EQUAL 8)
  message(FATAL_ERROR "NativeViewer requires a Windows x64 toolchain (also runnable under Wine).")
endif()
set(ROAD_PREVIEW_ROOT "${CMAKE_CURRENT_SOURCE_DIR}/../NativeSupport/infrastructure")
set(TREE_CATALOGUE_ROOT "${CMAKE_CURRENT_SOURCE_DIR}/../NativeSupport/core")
set(ENHANCED_VISUALS_SOURCES enhanced_visuals.cpp enhanced_weather.cpp ${TREE_CATALOGUE_ROOT}/assets/enhanced_visuals_table.cpp)
include("${CMAKE_CURRENT_SOURCE_DIR}/../NativeSupport/content.cmake")
# Launcher-owned CPU geometry, imported from the production crosswalk path.
# The viewer has no game graph/runtime or sibling-source dependency.
include(FetchContent)
set(CLIPPER2_UTILS OFF CACHE BOOL "" FORCE)
set(CLIPPER2_EXAMPLES OFF CACHE BOOL "" FORCE)
set(CLIPPER2_TESTS OFF CACHE BOOL "" FORCE)
set(CLIPPER2_USINGZ OFF CACHE STRING "" FORCE)
FetchContent_Declare(WorldOverhaulClipper2
  GIT_REPOSITORY https://github.com/AngusJohnson/Clipper2.git
  GIT_TAG ef88ee97c0e759792e43a2b2d8072def6c9244e8 SOURCE_SUBDIR CPP)
FetchContent_MakeAvailable(WorldOverhaulClipper2)
FetchContent_Declare(WorldOverhaulTess
  GIT_REPOSITORY https://github.com/memononen/libtess2.git
  GIT_TAG 8dbd6483e920311a58c9af10a10beb278efebc36
  PATCH_COMMAND ${CMAKE_COMMAND} -DTESS_SOURCE=<SOURCE_DIR>
    -P ${ROAD_PREVIEW_ROOT}/cmake/tess_precision.cmake
  SOURCE_SUBDIR source_only)
FetchContent_MakeAvailable(WorldOverhaulTess)
add_library(native_viewer_tess STATIC
  ${worldoverhaultess_SOURCE_DIR}/Source/bucketalloc.c ${worldoverhaultess_SOURCE_DIR}/Source/dict.c
  ${worldoverhaultess_SOURCE_DIR}/Source/geom.c ${worldoverhaultess_SOURCE_DIR}/Source/mesh.c
  ${worldoverhaultess_SOURCE_DIR}/Source/priorityq.c ${worldoverhaultess_SOURCE_DIR}/Source/sweep.c
  ${worldoverhaultess_SOURCE_DIR}/Source/tess.c)
target_include_directories(native_viewer_tess SYSTEM PUBLIC ${worldoverhaultess_SOURCE_DIR}/Include)
add_library(native_viewer_crossing_geometry STATIC
  ${ROAD_PREVIEW_ROOT}/rendering/road_crossing_preview.cpp
  ${ROAD_PREVIEW_ROOT}/builder/junctions/managed_surface_triangulation.cpp
  ${ROAD_PREVIEW_ROOT}/builder/network/managed_segment_tail.cpp
  ${ROAD_PREVIEW_ROOT}/builder/network/managed_endpoint_tail.cpp
  ${ROAD_PREVIEW_ROOT}/builder/network/managed_lane_policy.cpp
  ${ROAD_PREVIEW_ROOT}/builder/junctions/managed_junction.cpp
  ${ROAD_PREVIEW_ROOT}/builder/junctions/managed_junction_geometry.cpp
  ${ROAD_PREVIEW_ROOT}/builder/junctions/managed_junction_approach_geometry.cpp
  ${ROAD_PREVIEW_ROOT}/builder/junctions/managed_junction_priority.cpp
  ${ROAD_PREVIEW_ROOT}/builder/tools/lane_attachment_selector.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/managed_road_cuts.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/network_model.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/junction_derivation.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/turn_allocation.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/derived_junction_adapter.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/lane_alignment.cpp
  ${ROAD_PREVIEW_ROOT}/builder/core/seam_origin.cpp
  ${ROAD_PREVIEW_ROOT}/router/network/graph_only_content.cpp
  ${ROAD_PREVIEW_ROOT}/router/network/managed_segment_traffic.cpp
  ${ROAD_PREVIEW_ROOT}/router/network/managed_traffic_graph.cpp
  ${ROAD_PREVIEW_ROOT}/router/navigation/navigation_reclamation.cpp
  ${ROAD_PREVIEW_ROOT}/router/navigation/navigation_reclamation_steps.cpp
  ${ROAD_PREVIEW_ROOT}/router/navigation/navigation_reclamation_input.cpp
  ${ROAD_PREVIEW_ROOT}/router/navigation/traffic_navigation_sections.cpp
  ${ROAD_PREVIEW_ROOT}/router/network/managed_preview_geometry.cpp
  ${ROAD_PREVIEW_ROOT}/rendering/c3d_geometry_cpu.cpp
  ${ROAD_PREVIEW_ROOT}/rendering/road_markings.cpp
  ${ROAD_PREVIEW_ROOT}/rendering/junction_signal_visuals.cpp
  ${ROAD_PREVIEW_ROOT}/rendering/managed_junction_priority_visuals.cpp)
target_include_directories(native_viewer_crossing_geometry PRIVATE ${ROAD_PREVIEW_ROOT})
target_compile_features(native_viewer_crossing_geometry PRIVATE cxx_std_20)
target_compile_options(native_viewer_crossing_geometry PRIVATE /Gy /utf-8)
target_compile_definitions(native_viewer_crossing_geometry PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_link_libraries(native_viewer_crossing_geometry PUBLIC Clipper2 native_viewer_tess)
set_target_properties(native_viewer_crossing_geometry native_viewer_tess Clipper2 PROPERTIES
  MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
set(ROAD_PREVIEW_SOURCES road_preview.cpp road_crossing_preview.cpp road_junction_topology.cpp road_junction_controls.cpp road_junction_mesh_parts.cpp
  citizen_preview.cpp vehicle_preview.cpp
  ${TREE_CATALOGUE_ROOT}/citizens/looks_data.cpp
  ${TREE_CATALOGUE_ROOT}/citizens/looks_pick.cpp
  ${TREE_CATALOGUE_ROOT}/citizens/rig_check.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/road_geometry_probe.cpp
  ${ROAD_PREVIEW_ROOT}/builder/core/builder_constants_core.cpp)
set(TREE_CATALOGUE_SOURCES tree_catalogue.cpp forest_layer.cpp
  ${TREE_CATALOGUE_ROOT}/assets/tree_types_composer.cpp
  ${TREE_CATALOGUE_ROOT}/assets/asset_paths.cpp
  ${TREE_CATALOGUE_ROOT}/json.cpp)
set(RAIL_PREVIEW_SOURCES rail_preview.cpp rail_structure_preview.cpp bridge_preview.cpp bridge_asset_preview.cpp
  ${ROAD_PREVIEW_ROOT}/builder/families/rail/rail_geometry.cpp
  ${ROAD_PREVIEW_ROOT}/builder/families/rail/rail_metro_walls_core.cpp
  ${ROAD_PREVIEW_ROOT}/builder/families/rail/rail_structure.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/structure_plan.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/structure_records.cpp)
add_executable(WorldOverhaulNativeViewer WIN32 main.cpp frame_stream.cpp footpath_photo.cpp road_layer.cpp orbit_cursor.cpp ${ROAD_PREVIEW_SOURCES} ${RAIL_PREVIEW_SOURCES} ${TREE_CATALOGUE_SOURCES} billboard_layer.cpp camera_controller.cpp engine_host.cpp native_shadow.cpp native_water.cpp terrain_cache.cpp terrain_preset.cpp terrain_scene.cpp command_server.cpp ../InjectorUpdater/src/json.cpp)
target_sources(WorldOverhaulNativeViewer PRIVATE ${ENHANCED_VISUALS_SOURCES} terrain_border.cpp road_comparison.cpp surface_sheet_capture.cpp surface_sheet_model.cpp surface_sheet_image.cpp surface_sheet_texture.cpp capture_png.cpp)
target_sources(WorldOverhaulNativeViewer PRIVATE scene_file.cpp scene_heightmap.cpp scene_building.cpp scene_crossing.cpp
  scene_crossing_surface.cpp scene_routes.cpp mixed_scene.cpp scene_vegetation.cpp scene_audio.cpp traffic_flow.cpp scene_citizen.cpp)
set(FLOW_SOURCES flow_simulation.cpp flow/flow.cpp flow/flow_kernel_avx2.cpp flow/flow_kernel_sse2.cpp flow/water_points.cpp)
set_source_files_properties(flow/flow_kernel_avx2.cpp PROPERTIES COMPILE_OPTIONS /arch:AVX2)
target_sources(WorldOverhaulNativeViewer PRIVATE scene_recording.cpp recording_sink.cpp
  flowing_water.cpp flowing_water.rc ${FLOW_SOURCES})
target_link_libraries(WorldOverhaulNativeViewer PRIVATE xmllite mfuuid comdlg32)
target_sources(WorldOverhaulNativeViewer PRIVATE preview_effects.cpp native_preview_animation.cpp
  native_preview_particles.cpp preview_particle_library.cpp native_preview_audio.cpp preview_sound_profile.cpp
  vehicle_motion.cpp vehicle_motion_script.cpp vehicle_cargo.cpp vehicle_trainset.cpp)
target_sources(WorldOverhaulNativeViewer PRIVATE capture_metadata.cpp capture_light.cpp capture_weather.cpp capture_material.cpp sheet_detail_facts.cpp)
target_sources(WorldOverhaulNativeViewer PRIVATE comparison_identity.cpp comparison_light.cpp comparison_material.cpp)
# Receiver effects come from the selected installation's Core shader cache.
target_sources(WorldOverhaulNativeViewer PRIVATE core_effects.cpp
  world_light_layout.cpp world_light_source.cpp world_light_depth.cpp world_light_trees.cpp
  world_light_height.cpp world_light_renderer.cpp fixture_scene.cpp fixture_transform.cpp
  fixture_catalogue.cpp fixture_definition.cpp lamp_details.cpp scene_lights.cpp scene_plazas.cpp)
target_include_directories(WorldOverhaulNativeViewer PRIVATE . ${TREE_CATALOGUE_ROOT} ../InjectorUpdater/src ${ROAD_PREVIEW_ROOT})
set_target_properties(WorldOverhaulNativeViewer PROPERTIES
  OUTPUT_NAME "WorldOverhaul.NativeViewer"
  CXX_STANDARD 20 CXX_STANDARD_REQUIRED YES
  MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
target_compile_definitions(WorldOverhaulNativeViewer PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(WorldOverhaulNativeViewer PRIVATE "$<$<COMPILE_LANGUAGE:CXX>:/W4;/permissive-;/utf-8;/Gy>")
target_link_options(WorldOverhaulNativeViewer PRIVATE /OPT:REF)
target_link_libraries(WorldOverhaulNativeViewer PRIVATE user32 shell32 ole32 gdi32 d3dcompiler bcrypt windowscodecs shlwapi native_viewer_crossing_geometry launcher_content)

include(CTest)
if(BUILD_TESTING)
  add_executable(native_viewer_flow_tests tests/flow_simulation_test.cpp ${FLOW_SOURCES})
  target_include_directories(native_viewer_flow_tests PRIVATE .)
  target_compile_features(native_viewer_flow_tests PRIVATE cxx_std_20)
  target_compile_definitions(native_viewer_flow_tests PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
  target_compile_options(native_viewer_flow_tests PRIVATE /UNDEBUG /utf-8)
  set_target_properties(native_viewer_flow_tests PROPERTIES MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
  add_test(NAME native_viewer_flow COMMAND native_viewer_flow_tests)
  foreach(part IN ITEMS scene_file scene_heightmap scene_audio scene_building scene_crossing scene_crossing_surface scene_routes scene_vegetation traffic_flow)
    set(target native_viewer_${part}_tests)
    add_executable(${target} tests/${part}_test.cpp ${part}.cpp)
    target_include_directories(${target} PRIVATE .)
    target_compile_features(${target} PRIVATE cxx_std_20)
    target_compile_definitions(${target} PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
    target_compile_options(${target} PRIVATE /UNDEBUG /utf-8 /Gy)
    set_target_properties(${target} PROPERTIES MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
    add_test(NAME native_viewer_${part} COMMAND ${target})
  endforeach()
  target_link_libraries(native_viewer_scene_crossing_tests PRIVATE launcher_content)
  target_link_options(native_viewer_scene_crossing_tests PRIVATE /OPT:REF)
  target_link_libraries(native_viewer_scene_file_tests PRIVATE xmllite shlwapi)
  target_link_libraries(native_viewer_scene_heightmap_tests PRIVATE windowscodecs ole32)
  add_executable(native_viewer_core_effects_tests tests/core_effects_test.cpp core_effects.cpp)
  target_include_directories(native_viewer_core_effects_tests PRIVATE .)
  target_compile_features(native_viewer_core_effects_tests PRIVATE cxx_std_20)
  target_compile_definitions(native_viewer_core_effects_tests PRIVATE WIN32_LEAN_AND_MEAN NOMINMAX)
  target_link_libraries(native_viewer_core_effects_tests PRIVATE bcrypt d3dcompiler)
  add_test(NAME native_viewer_core_effects COMMAND native_viewer_core_effects_tests)
  foreach(test IN ITEMS transform scene)
    set(target native_viewer_fixture_${test}_tests)
    add_executable(${target} tests/fixture_${test}_test.cpp fixture_transform.cpp)
    if(test STREQUAL "scene")
      target_sources(${target} PRIVATE fixture_scene.cpp world_light_source.cpp world_light_layout.cpp ../InjectorUpdater/src/json.cpp)
    endif()
    target_include_directories(${target} PRIVATE .)
    target_compile_features(${target} PRIVATE cxx_std_20)
    add_test(NAME native_viewer_fixture_${test} COMMAND ${target})
  endforeach()
  foreach(test IN ITEMS layout source height)
    set(target native_viewer_world_light_${test}_tests)
    add_executable(${target} tests/world_light_${test}_test.cpp)
    if(NOT test STREQUAL "height")
      target_sources(${target} PRIVATE world_light_layout.cpp)
    endif()
    if(test STREQUAL "source")
      target_sources(${target} PRIVATE world_light_source.cpp)
    endif()
    target_include_directories(${target} PRIVATE .)
    target_compile_features(${target} PRIVATE cxx_std_20)
    add_test(NAME native_viewer_world_light_${test} COMMAND ${target})
  endforeach()
  add_executable(native_viewer_graphics_settings_tests tests/graphics_settings_test.cpp)
  target_include_directories(native_viewer_graphics_settings_tests PRIVATE .)
  target_compile_features(native_viewer_graphics_settings_tests PRIVATE cxx_std_20)
  add_test(NAME native_viewer_graphics_settings COMMAND native_viewer_graphics_settings_tests)
  add_executable(native_viewer_enhanced_visuals_tests tests/enhanced_visuals_test.cpp ${ENHANCED_VISUALS_SOURCES})
  target_include_directories(native_viewer_enhanced_visuals_tests PRIVATE . ${TREE_CATALOGUE_ROOT})
  target_compile_features(native_viewer_enhanced_visuals_tests PRIVATE cxx_std_20)
  target_compile_definitions(native_viewer_enhanced_visuals_tests PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
  target_compile_options(native_viewer_enhanced_visuals_tests PRIVATE /utf-8)
  add_test(NAME native_viewer_enhanced_visuals COMMAND native_viewer_enhanced_visuals_tests)
  add_executable(native_viewer_camera_tests tests/camera_policy_test.cpp camera_controller.cpp)
  target_include_directories(native_viewer_camera_tests PRIVATE .)
  target_compile_features(native_viewer_camera_tests PRIVATE cxx_std_20)
  target_compile_options(native_viewer_camera_tests PRIVATE /UNDEBUG /utf-8)
  add_test(NAME native_viewer_camera COMMAND native_viewer_camera_tests)
  add_executable(native_viewer_time_tests tests/time_of_day_test.cpp)
  target_include_directories(native_viewer_time_tests PRIVATE .)
  target_compile_features(native_viewer_time_tests PRIVATE cxx_std_20)
  target_compile_options(native_viewer_time_tests PRIVATE /utf-8)
  add_test(NAME native_viewer_time COMMAND native_viewer_time_tests)
  add_executable(native_viewer_playback_tests tests/preview_clock_test.cpp)
  add_executable(native_viewer_motion_path_tests tests/vehicle_motion_path_test.cpp)
  add_executable(native_viewer_motion_script_tests tests/vehicle_motion_script_test.cpp vehicle_motion_script.cpp
    vehicle_cargo.cpp preview_particle_library.cpp)
  target_compile_definitions(native_viewer_motion_script_tests PRIVATE WIN32_LEAN_AND_MEAN NOMINMAX)
  add_executable(native_viewer_motion_cargo_tests tests/vehicle_cargo_test.cpp vehicle_cargo.cpp)
  add_executable(native_viewer_motion_trainset_tests tests/vehicle_trainset_test.cpp vehicle_trainset.cpp)
  foreach(part IN ITEMS path script cargo trainset)
    target_include_directories(native_viewer_motion_${part}_tests PRIVATE .)
    target_compile_features(native_viewer_motion_${part}_tests PRIVATE cxx_std_20)
    target_compile_options(native_viewer_motion_${part}_tests PRIVATE /UNDEBUG /utf-8)
    add_test(NAME native_viewer_motion_${part} COMMAND native_viewer_motion_${part}_tests)
  endforeach()
  add_executable(native_viewer_running_gear_tests tests/preview_running_gear_test.cpp)
  target_include_directories(native_viewer_running_gear_tests PRIVATE .)
  target_compile_features(native_viewer_running_gear_tests PRIVATE cxx_std_20)
  add_test(NAME native_viewer_running_gear COMMAND native_viewer_running_gear_tests)
  add_executable(native_viewer_sound_profile_tests tests/preview_sound_profile_test.cpp preview_sound_profile.cpp)
  target_include_directories(native_viewer_sound_profile_tests PRIVATE .)
  target_compile_features(native_viewer_sound_profile_tests PRIVATE cxx_std_20)
  target_compile_options(native_viewer_sound_profile_tests PRIVATE /UNDEBUG /utf-8)
  add_test(NAME native_viewer_sound_profile COMMAND native_viewer_sound_profile_tests)
  add_executable(native_viewer_sound_curves_tests tests/preview_sound_curves_test.cpp preview_sound_profile.cpp)
  target_include_directories(native_viewer_sound_curves_tests PRIVATE .)
  target_compile_features(native_viewer_sound_curves_tests PRIVATE cxx_std_20)
  target_compile_options(native_viewer_sound_curves_tests PRIVATE /UNDEBUG /utf-8)
  add_test(NAME native_viewer_sound_curves COMMAND native_viewer_sound_curves_tests)
  target_include_directories(native_viewer_playback_tests PRIVATE .)
  target_compile_features(native_viewer_playback_tests PRIVATE cxx_std_20)
  target_compile_options(native_viewer_playback_tests PRIVATE /UNDEBUG)
  add_test(NAME native_viewer_playback COMMAND native_viewer_playback_tests)
  add_executable(native_viewer_terrain_preset_tests tests/terrain_preset_test.cpp)
  target_include_directories(native_viewer_terrain_preset_tests PRIVATE .)
  target_compile_features(native_viewer_terrain_preset_tests PRIVATE cxx_std_20)
  target_compile_options(native_viewer_terrain_preset_tests PRIVATE /UNDEBUG /utf-8)
  add_test(NAME native_viewer_terrain_preset COMMAND native_viewer_terrain_preset_tests)
  add_executable(native_viewer_fog_tests tests/fog_policy_test.cpp)
  target_include_directories(native_viewer_fog_tests PRIVATE .)
  target_compile_features(native_viewer_fog_tests PRIVATE cxx_std_20)
  target_compile_options(native_viewer_fog_tests PRIVATE /UNDEBUG /utf-8)
  add_test(NAME native_viewer_fog COMMAND native_viewer_fog_tests)
  add_executable(native_viewer_texture_staging_tests tests/native_texture_staging_test.cpp)
  target_include_directories(native_viewer_texture_staging_tests PRIVATE .)
  target_compile_features(native_viewer_texture_staging_tests PRIVATE cxx_std_20)
  target_compile_options(native_viewer_texture_staging_tests PRIVATE /utf-8)
  add_test(NAME native_viewer_texture_staging COMMAND native_viewer_texture_staging_tests)

add_executable(native_viewer_road_tests tests/road_preview_test.cpp ${ROAD_PREVIEW_SOURCES})
target_include_directories(native_viewer_road_tests PRIVATE . ${ROAD_PREVIEW_ROOT} ${TREE_CATALOGUE_ROOT})
target_compile_features(native_viewer_road_tests PRIVATE cxx_std_20)
target_compile_definitions(native_viewer_road_tests PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(native_viewer_road_tests PRIVATE /utf-8)
target_sources(native_viewer_road_tests PRIVATE ${TREE_CATALOGUE_ROOT}/json.cpp ${TREE_CATALOGUE_ROOT}/assets/asset_paths.cpp)
target_compile_options(native_viewer_road_tests PRIVATE /Gy)
target_link_options(native_viewer_road_tests PRIVATE /OPT:REF)
target_link_libraries(native_viewer_road_tests PRIVATE native_viewer_crossing_geometry launcher_content)
set_target_properties(native_viewer_road_tests PROPERTIES MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

add_test(NAME native_viewer_road COMMAND native_viewer_road_tests)

add_executable(native_viewer_factory_connection_tests tests/factory_connection_preview_test.cpp)
target_include_directories(native_viewer_factory_connection_tests PRIVATE .)
target_compile_features(native_viewer_factory_connection_tests PRIVATE cxx_std_20)
target_compile_options(native_viewer_factory_connection_tests PRIVATE /UNDEBUG /utf-8)
add_test(NAME native_viewer_factory_connection COMMAND native_viewer_factory_connection_tests)

add_executable(native_viewer_bridge_asset_tests tests/bridge_asset_preview_test.cpp bridge_asset_preview.cpp road_junction_mesh_parts.cpp
  ${ROAD_PREVIEW_ROOT}/builder/core/builder_constants_core.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/structure_plan.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/structure_records.cpp)
target_include_directories(native_viewer_bridge_asset_tests PRIVATE . ${ROAD_PREVIEW_ROOT})
target_compile_features(native_viewer_bridge_asset_tests PRIVATE cxx_std_20)
target_compile_definitions(native_viewer_bridge_asset_tests PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(native_viewer_bridge_asset_tests PRIVATE /UNDEBUG /utf-8)
target_link_libraries(native_viewer_bridge_asset_tests PRIVATE launcher_content)
set_target_properties(native_viewer_bridge_asset_tests PROPERTIES MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
add_test(NAME native_viewer_bridge_asset COMMAND native_viewer_bridge_asset_tests)

add_executable(native_viewer_rail_profile_names_tests tests/rail_profile_names_test.cpp)
target_compile_features(native_viewer_rail_profile_names_tests PRIVATE cxx_std_20)
target_compile_definitions(native_viewer_rail_profile_names_tests PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(native_viewer_rail_profile_names_tests PRIVATE /utf-8)
target_link_options(native_viewer_rail_profile_names_tests PRIVATE /OPT:REF)
target_link_libraries(native_viewer_rail_profile_names_tests PRIVATE launcher_content)
set_target_properties(native_viewer_rail_profile_names_tests PROPERTIES MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
add_test(NAME native_viewer_rail_profile_names COMMAND native_viewer_rail_profile_names_tests)

add_executable(native_viewer_crossing_tests tests/road_crossing_preview_test.cpp road_crossing_preview.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/road_geometry_probe.cpp
  ${ROAD_PREVIEW_ROOT}/builder/core/builder_constants_core.cpp)
target_include_directories(native_viewer_crossing_tests PRIVATE . ${ROAD_PREVIEW_ROOT})
target_compile_features(native_viewer_crossing_tests PRIVATE cxx_std_20)
target_compile_definitions(native_viewer_crossing_tests PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(native_viewer_crossing_tests PRIVATE /Gy /UNDEBUG /utf-8)
target_link_options(native_viewer_crossing_tests PRIVATE /OPT:REF)
target_link_libraries(native_viewer_crossing_tests PRIVATE native_viewer_crossing_geometry)
set_target_properties(native_viewer_crossing_tests PROPERTIES MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
add_test(NAME native_viewer_crossings COMMAND native_viewer_crossing_tests)

add_executable(native_viewer_junction_tests tests/road_junction_topology_test.cpp road_junction_topology.cpp
  ${ROAD_PREVIEW_ROOT}/builder/roads/road_geometry_probe.cpp
  ${ROAD_PREVIEW_ROOT}/builder/core/builder_constants_core.cpp)
target_include_directories(native_viewer_junction_tests PRIVATE . ${ROAD_PREVIEW_ROOT})
target_compile_features(native_viewer_junction_tests PRIVATE cxx_std_20)
target_compile_definitions(native_viewer_junction_tests PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(native_viewer_junction_tests PRIVATE /Gy /UNDEBUG /utf-8)
target_link_options(native_viewer_junction_tests PRIVATE /OPT:REF)
target_link_libraries(native_viewer_junction_tests PRIVATE native_viewer_crossing_geometry launcher_content)
set_target_properties(native_viewer_junction_tests PROPERTIES MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
add_test(NAME native_viewer_junctions COMMAND native_viewer_junction_tests)

add_executable(native_viewer_junction_controls_tests tests/road_junction_controls_test.cpp road_junction_mesh_parts.cpp)
target_include_directories(native_viewer_junction_controls_tests PRIVATE . ${ROAD_PREVIEW_ROOT})
target_compile_features(native_viewer_junction_controls_tests PRIVATE cxx_std_20)
target_compile_definitions(native_viewer_junction_controls_tests PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(native_viewer_junction_controls_tests PRIVATE /UNDEBUG /utf-8)
add_test(NAME native_viewer_junction_controls COMMAND native_viewer_junction_controls_tests)

set(CITIZEN_SOURCES citizen_preview.cpp
  ${TREE_CATALOGUE_ROOT}/citizens/looks_data.cpp ${TREE_CATALOGUE_ROOT}/citizens/looks_pick.cpp
  ${TREE_CATALOGUE_ROOT}/citizens/rig_check.cpp ${TREE_CATALOGUE_ROOT}/json.cpp
  ${TREE_CATALOGUE_ROOT}/assets/asset_paths.cpp)
add_executable(native_viewer_scene_citizen_tests tests/scene_citizen_test.cpp scene_citizen.cpp ${CITIZEN_SOURCES})
target_include_directories(native_viewer_scene_citizen_tests PRIVATE . ${TREE_CATALOGUE_ROOT})
target_compile_features(native_viewer_scene_citizen_tests PRIVATE cxx_std_20)
target_compile_options(native_viewer_scene_citizen_tests PRIVATE /Gy /utf-8)
target_link_options(native_viewer_scene_citizen_tests PRIVATE /OPT:REF)
add_executable(native_viewer_citizen_tests tests/citizen_preview_test.cpp ${CITIZEN_SOURCES})
target_include_directories(native_viewer_citizen_tests PRIVATE . ${TREE_CATALOGUE_ROOT})
target_compile_features(native_viewer_citizen_tests PRIVATE cxx_std_20)
target_compile_options(native_viewer_citizen_tests PRIVATE /Gy /utf-8)
target_link_options(native_viewer_citizen_tests PRIVATE /OPT:REF)

add_executable(native_viewer_vehicle_tests tests/vehicle_preview_test.cpp vehicle_preview.cpp)
target_include_directories(native_viewer_vehicle_tests PRIVATE .)
target_compile_features(native_viewer_vehicle_tests PRIVATE cxx_std_20)
target_compile_options(native_viewer_vehicle_tests PRIVATE /utf-8)
add_test(NAME native_viewer_vehicles COMMAND native_viewer_vehicle_tests)

add_executable(native_viewer_tree_catalogue_tests tests/tree_catalogue_test.cpp tree_catalogue.cpp
  ${TREE_CATALOGUE_ROOT}/assets/tree_types_composer.cpp
  ${TREE_CATALOGUE_ROOT}/assets/asset_paths.cpp
  ${TREE_CATALOGUE_ROOT}/json.cpp)
target_include_directories(native_viewer_tree_catalogue_tests PRIVATE . ${TREE_CATALOGUE_ROOT})
target_compile_features(native_viewer_tree_catalogue_tests PRIVATE cxx_std_20)
target_compile_definitions(native_viewer_tree_catalogue_tests PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(native_viewer_tree_catalogue_tests PRIVATE /utf-8)
set(NATIVE_VIEWER_TEST_GAME_ROOT "" CACHE PATH "Explicit isolated game fixture root for asset-backed NativeViewer tests")
if(NATIVE_VIEWER_TEST_GAME_ROOT)
  if(NOT IS_DIRECTORY "${NATIVE_VIEWER_TEST_GAME_ROOT}/media_soviet" OR
     NOT IS_DIRECTORY "${NATIVE_VIEWER_TEST_GAME_ROOT}/WorldOverhaul")
    message(FATAL_ERROR "NATIVE_VIEWER_TEST_GAME_ROOT must contain media_soviet and WorldOverhaul")
  endif()
  add_test(NAME native_viewer_citizens COMMAND native_viewer_citizen_tests
    "${NATIVE_VIEWER_TEST_GAME_ROOT}" "${CMAKE_CURRENT_BINARY_DIR}/citizen-test-fixture")
  add_test(NAME native_viewer_scene_citizens COMMAND native_viewer_scene_citizen_tests
      "${NATIVE_VIEWER_TEST_GAME_ROOT}" "${CMAKE_CURRENT_BINARY_DIR}/scene-citizen-test-fixture")
  add_test(NAME native_viewer_tree_catalogue COMMAND native_viewer_tree_catalogue_tests "${NATIVE_VIEWER_TEST_GAME_ROOT}")
  add_test(NAME native_viewer_vehicle_catalogue COMMAND native_viewer_vehicle_tests "${NATIVE_VIEWER_TEST_GAME_ROOT}")
else()
  message(STATUS "NativeViewer asset-backed tests omitted: set NATIVE_VIEWER_TEST_GAME_ROOT to an isolated game fixture root")
endif()
endif() # BUILD_TESTING
