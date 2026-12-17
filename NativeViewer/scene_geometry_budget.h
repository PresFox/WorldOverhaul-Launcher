#pragma once
#include "shader_profile.h"
#include <cstddef>
#include <stdexcept>
#include <string>

namespace native_viewer {
// Sleepers and guideway slices share cached meshes and materials. Keep their placements
// bounded independently so adding track does not crowd out props or buildings.
// The public API's limit on user-supplied arrays remains separate.
struct SceneGeometryBudget {
    static constexpr std::size_t model_limit=4096;
    static constexpr std::size_t sleeper_limit=16384;
    static constexpr std::size_t guideway_limit=16384;
    static constexpr std::size_t index_limit=3000000;

    void add_model(ModelShaderProfile profile,bool guideway_slice=false) {
        if(profile==ModelShaderProfile::Sleeper) {
            if(++sleepers>sleeper_limit)
                throw std::invalid_argument("Scene exceeds "+std::to_string(sleeper_limit)+
                    " railway sleepers. Shorten the track or split the scene.");
        }else if(guideway_slice) {
            if(++guideway_slices>guideway_limit)
                throw std::invalid_argument("Scene exceeds "+std::to_string(guideway_limit)+
                    " guideway slices. Shorten the raised track or split the scene.");
        }else if(++models>model_limit)
            throw std::invalid_argument("Scene exceeds "+std::to_string(model_limit)+
                " placed models, excluding railway sleepers and guideway slices.");
    }
    void add_indices(std::size_t count) {
        if(count>index_limit-indices)
            throw std::invalid_argument("Scene exceeds "+std::to_string(index_limit)+" surface indices.");
        indices+=count;
    }
private:
    std::size_t models{},sleepers{},guideway_slices{},indices{};
};
}
