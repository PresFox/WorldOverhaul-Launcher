#include "sheet_detail_facts.h"
#include "../InjectorUpdater/src/json.h"
#include <windows.h>
#include <algorithm>
#include <charconv>
#include <limits>
#include <set>
#include <stdexcept>
#include <string_view>

namespace native_viewer {
namespace {
using updater::Json;
using Groups = std::vector<SheetDetailGroup>;
using Fields = std::vector<SheetDetailLine>;

std::wstring wide(std::string_view text) {
    if (text.empty()) return {};
    if (text.size() > (std::numeric_limits<int>::max)())
        throw std::length_error("Sheet detail text is too long");
    const auto bytes = static_cast<int>(text.size());
    const int size = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, text.data(), bytes, nullptr, 0);
    if (!size) throw std::runtime_error("Invalid UTF-8 in sheet details");
    std::wstring output(size,L'\0');
    MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, text.data(), bytes, output.data(), size);
    return output;
}

std::wstring display(const Json* value) {
    if (!value || value->is_null()) return L"Unavailable";
    if (value->is_bool()) return value->as_bool() ? L"On" : L"Off";
    if (value->is_string()) return value->as_string().empty() ? L"Empty" : wide(value->as_string());
    if (value->is_integer()) return std::to_wstring(value->as_int64());
    if (value->is_number()) {
        // Native shader and post parameters are floats stored in JSON doubles.
        // Print the shortest decimal that recovers the original native value.
        char chars[64];
        const double n = value->as_number();
        const float f = static_cast<float>(n);
        auto result = static_cast<double>(f) == n
            ? std::to_chars(chars,chars+sizeof(chars),f)
            : std::to_chars(chars,chars+sizeof(chars),n);
        if (result.ec != std::errc{}) throw std::runtime_error("Cannot format a sheet detail number");
        return wide(std::string_view(chars,static_cast<size_t>(result.ptr-chars)));
    }
    if (value->is_array()) {
        std::wstring text;
        for (const auto& item : value->items()) {
            if (!text.empty()) text += L", ";
            text += display(&item);
        }
        return text.empty() ? L"None" : text;
    }
    return wide(value->dump());
}

std::wstring display_field(std::string_view key, const Json* value) {
    constexpr std::array<std::string_view, 8> file_fields{
        "sourceFile", "nativeFileName", "authoredReference", "loaderReference",
        "file", "authoredFile", "fxEffect", "sfx"
    };
    if (value && value->is_string() && !value->as_string().empty() &&
        std::find(file_fields.begin(),file_fields.end(),key)!=file_fields.end()) {
        const std::string_view path=value->as_string();
        const auto separator=path.find_last_of("/\\");
        return wide(separator==path.npos ? path : path.substr(separator+1));
    }
    return display(value);
}

void field(Fields& lines, std::wstring label, const Json& from, const char* key) {
    lines.push_back({std::move(label),display_field(key,from.find(key))});
}

std::wstring number_ranges(std::vector<std::int64_t> numbers) {
    std::sort(numbers.begin(),numbers.end());
    std::wstring text;
    for (size_t begin = 0; begin < numbers.size();) {
        auto end = begin + 1;
        while (end < numbers.size() && numbers[end] == numbers[end-1]+1) ++end;
        if (!text.empty()) text += L", ";
        text += std::to_wstring(numbers[begin]);
        if (end > begin+1) text += L"–"+std::to_wstring(numbers[end-1]);
        begin = end;
    }
    return text.empty() ? L"None" : text;
}

// Give known native descriptors readable labels while retaining new ones
// verbatim when the material capture gains fields.
class MaterialFields {
public:
    MaterialFields(const Json& object, Fields& lines) : object_(object), lines_(lines) {}
    const Json* take(std::string_view key) {
        seen_.insert(key);
        return object_.find(key);
    }
    void one(std::wstring label, const char* key) {
        if (const auto* value=take(key)) lines_.push_back({std::move(label),display_field(key,value)});
    }
    void pair(std::wstring label, const char* a, const char* b, std::wstring_view join=L" / ") {
        const auto* first=take(a);
        const auto* second=take(b);
        if (first || second) {
            const bool unavailable=(!first || first->is_null()) && (!second || second->is_null());
            lines_.push_back({std::move(label),unavailable ? L"Unavailable" : display(first)+std::wstring(join)+display(second)});
        }
    }
    void parameters(std::wstring label, const char* key) {
        const auto* values=take(key);
        if (!values || !values->is_object()) {
            lines_.push_back({std::move(label),display(values)});
        } else if (values->members().empty()) {
            lines_.push_back({std::move(label),L"None"});
        } else {
            for (const auto& [name,value] : values->members())
                lines_.push_back({label+L" · "+wide(name),display(&value)});
        }
    }
    void remaining() {
        for (const auto& [key,value] : object_.members()) {
            if (!seen_.contains(key)) lines_.push_back({wide(key),display(&value)});
        }
    }
private:
    const Json& object_;
    Fields& lines_;
    std::set<std::string_view> seen_;
};

void material_groups(Groups& groups, const Json& material) {
    auto& summary=groups.emplace_back(SheetDetailGroup{L"Native material",{}});
    MaterialFields facts(material,summary.lines);
    facts.one(L"Source MTL","sourceFile");
    facts.one(L"Native MTL name","nativeFileName");
    facts.one(L"Submaterial","submaterialName");
    facts.pair(L"Submaterial index / count","submaterialIndex","submaterialCount");
    facts.one(L"Diffuse RGBA","diffuseColor");
    facts.one(L"Specular RGBA","specularColor");
    facts.one(L"Ambient RGBA","ambientColor");
    facts.one(L"Specular power","specularPower");
    facts.parameters(L"Custom floats","customFloats");
    facts.parameters(L"Custom vectors","customVectors");
    // The comparison JSON also carries process handles and ordered copies of
    // the submaterial names and custom values already represented on the sheet.
    facts.take("native");
    facts.take("submaterialNames");
    facts.take("customFloatEntries");
    std::vector<std::int64_t> unbound;
    const auto& slots = material.at("slots").items();
    for (const auto& slot : slots)
        if (!slot.at("bound").as_bool()) unbound.push_back(slot.at("slot").as_int64());
    summary.lines.push_back({L"Bound slots",std::to_wstring(slots.size()-unbound.size())});
    summary.lines.push_back({L"Unbound slots",number_ranges(std::move(unbound))});
    facts.take("slots");
    facts.remaining();

    for (const auto& slot : slots) {
        if (!slot.at("bound").as_bool()) continue;
        const auto index = slot.at("slot").as_int64();
        std::wstring title = L"Texture slot "+std::to_wstring(index);
        constexpr std::array names{L"Diffuse",L"Specular",L"Normal"};
        if (index>=0 && index<static_cast<std::int64_t>(names.size()))
            title += std::wstring(L" · ")+names[static_cast<size_t>(index)];
        auto& lines=groups.emplace_back(SheetDetailGroup{std::move(title),{}}).lines;
        MaterialFields texture(slot,lines);
        texture.take("slot");
        texture.take("native");
        texture.pair(L"Material binding / fallback","bound","fallback");
        texture.one(L"Authored token","authoredToken");
        texture.one(L"Authored reference","authoredReference");
        texture.one(L"Staged reference","loaderReference");
        texture.one(L"Native texture name","nativeFileName");
        texture.one(L"Source DDS","sourceFile");
        texture.pair(L"C3D format / type","c3dFormat","type");
        texture.pair(L"C3D size","c3dWidth","c3dHeight",L" × ");
        texture.pair(L"C3D memory size","c3dWidthInMemory","c3dHeightInMemory",L" × ");
        texture.pair(L"D3D resource / shader view","hasResource","hasShaderView");
        texture.pair(L"Resource / view dimension","resourceDimension","viewDimension");
        texture.pair(L"Resource format / DXGI","formatName","dxgiFormat");
        texture.pair(L"Shader view format / DXGI","viewFormatName","viewDxgiFormat");
        texture.pair(L"D3D resource size","width","height",L" × ");
        texture.pair(L"Mip levels / array size","mipLevels","arraySize");
        texture.one(L"Cube texture","cube");
        texture.pair(L"MSAA samples / quality","sampleCount","sampleQuality");
        texture.pair(L"D3D usage / bind flags","usage","bindFlags");
        texture.pair(L"CPU access / misc flags","cpuAccessFlags","miscFlags");
        texture.remaining();
    }
}

SheetDetailGroup& group(Groups& groups, std::wstring_view title) {
    const auto found = std::find_if(groups.begin(),groups.end(),[&](const SheetDetailGroup& g){return g.title==title;});
    if (found!=groups.end()) return *found;
    return groups.emplace_back(SheetDetailGroup{std::wstring(title),{}});
}

std::wstring_view shader_group(std::string_view key) {
    if (key.starts_with("POST_")) return L"Post shader";
    if (key.starts_with("VOLUMEFOG_") || key.starts_with("SKYFOG_")) return L"Fog shader";
    return L"Lens and other shader values";
}

Groups phase_facts(const Json& frame) {
    Groups groups;
    Fields light;
    field(light,L"Moving light",frame,"movingLight");
    field(light,L"Visual cycle date",frame,"cycleDate");
    field(light,L"Viewer hour",frame,"timeOfDay");
    field(light,L"Darkness",frame,"darkness");
    const auto& native = frame.at("light");
    field(light,L"Direction XYZ",native,"sunDirection");
    field(light,L"Diffuse RGBA",native,"sunDiffuse");
    field(light,L"Specular RGBA",native,"sunSpecular");
    field(light,L"Ambient RGBA",native,"sunAmbient");
    groups.push_back({L"Directional light",std::move(light)});
    const auto& p = frame.at("post");
    groups.push_back({L"Luminance · measured / adapted",{{L"",display(p.find("measuredLuminance"))+
        L" / "+display(p.find("adaptedLuminance"))}}});

    Fields weather;
    field(weather,L"Season",frame,"season");
    field(weather,L"Era",frame,"era");
    if (const auto* fixtures=frame.find("streetlights")) {
        if (fixtures->at("powered").as_bool()) field(weather,L"Streetlight",*fixtures,"catalogId");
        else weather.push_back({L"Streetlights",L"Off"});
        weather.push_back({L"Poles",std::to_wstring(fixtures->at("poles").items().size())});
    }
    field(weather,L"Weather light",native,"isWeather");
    field(weather,L"Active light file",native,"file");
    const auto& endpoints = frame.at("weather");
    const auto& source = endpoints.at("source");
    const auto& target = endpoints.at("destination");
    if (display(source.find("file"))!=display(native.find("file")))
        field(weather,L"Source file",source,"file");
    field(weather,L"Authored file",source,"authoredFile");
    if (display(target.find("file"))!=display(source.find("file")) ||
        display(target.find("authoredFile"))!=display(source.find("authoredFile"))) {
        field(weather,L"Target file",target,"file");
        field(weather,L"Authored target",target,"authoredFile");
    }
    field(weather,L"Weather fade",endpoints,"fade");
    if (const auto* fade = frame.find("fade")) {
        field(weather,L"Bound fade target",*fade,"file");
        field(weather,L"Bound transition",*fade,"factor");
    }
    field(weather,L"Fog RGBA",native,"fogColor");
    field(weather,L"Fog density",native,"fogDensity");
    field(weather,L"Fog power",native,"fogPow");
    field(weather,L"Volume fog override",native,"fogOverride");
    field(weather,L"Preview fog override",native,"previewFogOverride");
    groups.push_back({L"Weather and fog",std::move(weather)});

    Fields effects;
    field(effects,L"Clouds RGBA",native,"cloudsFactor");
    field(effects,L"Particles RGBA",native,"particleFactor");
    field(effects,L"Fire factor",native,"particleFireFactor");
    field(effects,L"FX",native,"fxEffect");
    field(effects,L"FX distance",native,"fxEffectDistance");
    field(effects,L"FX movement",native,"fxEffectMovementFactor");
    field(effects,L"SFX",native,"sfx");
    groups.push_back({L"Clouds and effects",std::move(effects)});

    Fields post;
    field(post,L"Middle gray",p,"middleGray");
    field(post,L"Bloom scale",p,"bloomScale");
    field(post,L"Bright threshold",p,"brightThreshold");
    field(post,L"Bright offset",p,"brightOffset");
    field(post,L"Volume fog",p,"volumeFog");
    field(post,L"Smooth particles",p,"smoothParticles");
    field(post,L"Heat particles",p,"heatParticles");
    groups.push_back({L"Post-processing",std::move(post)});

    const auto& floats = frame.at("shaderFloats");
    if (floats.is_object()) {
        for (const auto& [key,value] : floats.members())
            group(groups,shader_group(key)).lines.push_back({wide(key),display(&value)});
    } else {
        group(groups,L"Shader scalars").lines.push_back({L"Values",display(&floats)});
    }
    auto& vectors = group(groups,L"Shader vectors and bindings").lines;
    const auto& native_vectors = frame.at("shaderVectors");
    if (native_vectors.is_object()) {
        for (const auto& [key,value] : native_vectors.members()) vectors.push_back({wide(key),display(&value)});
    } else {
        vectors.push_back({L"Vectors",display(&native_vectors)});
    }
    field(vectors,L"Disabled",frame,"shaderDisabled");
    field(vectors,L"Read from",frame,"shaderValueSource");
    return groups;
}

Groups compare_poses(const std::array<const Json*,3>& frames) {
    struct ComparedField {
        std::wstring section,label;
        std::array<std::wstring,3> values{L"Missing",L"Missing",L"Missing"};
    };
    std::vector<ComparedField> fields;
    std::array<std::wstring,3> poses;
    for (size_t pose=0; pose<frames.size(); ++pose) {
        if (!frames[pose]) throw std::invalid_argument("A sheet detail row is missing a camera pose");
        poses[pose] = display(frames[pose]->find("pose"));
        for (const auto& section : phase_facts(*frames[pose])) {
            for (const auto& line : section.lines) {
                const auto found = std::find_if(fields.begin(),fields.end(),[&](const ComparedField& entry) {
                    return entry.section==section.title && entry.label==line.label;
                });
                auto& field = found!=fields.end() ? *found : fields.emplace_back(ComparedField{section.title,line.label});
                field.values[pose]=line.value;
            }
        }
    }
    Groups output;
    for (const auto& field : fields) {
        auto& lines = group(output,field.section).lines;
        if (!field.label.empty() && field.values[0]==field.values[1] && field.values[0]==field.values[2]) {
            lines.push_back({field.label,field.values[0]});
        } else {
            for (size_t i=0; i<poses.size(); ++i)
                lines.push_back({field.label.empty() ? poses[i] : field.label+L" · "+poses[i],field.values[i]});
        }
    }
    return output;
}
}

ModelSheetDetails model_sheet_details(const updater::Json& material, const updater::Json& frames) {
    ModelSheetDetails details;
    material_groups(details.material,material);

    std::array<const Json*,11> captures{};
    for (const auto& frame : frames.items()) {
        const auto row=frame.at("sheetRow").as_int64(), col=frame.at("sheetColumn").as_int64();
        if (row<1 || row>4 || col<0 || col>2 || (row==4 && col==2))
            throw std::invalid_argument("Invalid model sheet coordinates in frame metadata");
        const auto index=static_cast<size_t>((row-1)*3+col);
        if (captures[index]) throw std::invalid_argument("Duplicate camera pose in model sheet metadata");
        captures[index]=&frame;
    }

    constexpr std::array phase_labels{L"Day",L"Night"};
    for (auto label:phase_labels) details.luminance.push_back({label,{}});
    for (size_t index=0; index<captures.size(); ++index) {
        const auto* frame=captures[index];
        const size_t phase=index==captures.size()-1?1:0;
        if (!frame || frame->string_at("phase")!=(phase==0?"day":"night"))
            throw std::invalid_argument("Model sheet frame has an unexpected lighting phase");
        const auto pose=display(frame->find("pose"));
        const auto& post=frame->at("post");
        details.luminance[phase].lines.push_back({pose,
            display(post.find("measuredLuminance"))+L" / "+display(post.find("adaptedLuminance"))});
        if (details.lighting[phase].empty()) {
            details.lighting_titles[phase]=std::wstring(phase_labels[phase])+L" lighting ("+pose+L")";
            details.lighting[phase]=phase_facts(*frame);
            std::erase_if(details.lighting[phase],[](const SheetDetailGroup& facts){
                return facts.title.starts_with(L"Luminance");
            });
        }
    }
    return details;
}

SheetDetailPanels sheet_detail_panels(const updater::Json& material, const updater::Json& frames) {
    SheetDetailPanels panels;
    material_groups(panels[0],material);
    std::array<std::array<const Json*,3>,4> captures{};
    for (const auto& frame : frames.items()) {
        const auto row=frame.at("sheetRow").as_int64(), col=frame.at("sheetColumn").as_int64();
        if (row<1 || row>4 || col<0 || col>2)
            throw std::invalid_argument("Invalid sheet coordinates in frame metadata");
        auto& pose=captures[static_cast<size_t>(row-1)][static_cast<size_t>(col)];
        if (pose) throw std::invalid_argument("Duplicate camera pose in sheet metadata");
        pose=&frame;
    }
    for (size_t i=0; i<captures.size(); ++i) panels[i+1]=compare_poses(captures[i]);
    return panels;
}
}
