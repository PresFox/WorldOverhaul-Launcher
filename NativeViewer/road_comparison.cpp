#include "road_comparison.h"
#include "comparison_identity.h"
#include "comparison_light.h"
#include "comparison_material.h"
#include "surface_sheet_capture.h"
#include <windows.h>
#include <objbase.h>
#include <algorithm>
#include <array>
#include <stdexcept>
#include <string>
#include <system_error>
#include <vector>

namespace native_viewer {
namespace fs = std::filesystem;
namespace {
constexpr std::array poses{"plan", "three_quarter", "grazing"};

bool valid_folder_name(std::wstring_view name) {
    if (name.empty() || name.size() > 255 || name.back() == L'.' || name.back() == L' ' ||
        name.find_first_of(L"<>:\"/\\|?*") != name.npos ||
        std::any_of(name.begin(), name.end(), [](wchar_t ch) { return ch < 32; })) return false;

    // Windows resolves device names even when followed by an extension.
    std::wstring stem(name.substr(0, name.find(L'.')));
    while (!stem.empty() && stem.back() == L' ') stem.pop_back();
    for (auto& ch : stem) if (ch >= L'a' && ch <= L'z') ch -= L'a' - L'A';
    if (stem == L"CON" || stem == L"PRN" || stem == L"AUX" || stem == L"NUL" ||
        stem == L"CONIN$" || stem == L"CONOUT$") return false;
    return !(stem.size() == 4 && (stem.starts_with(L"COM") || stem.starts_with(L"LPT")) &&
             std::wstring_view(L"123456789\u00B9\u00B2\u00B3").find(stem[3]) != name.npos);
}

void require_plain_directory(const fs::path& path) {
    const DWORD attributes = GetFileAttributesW(path.c_str());
    if (attributes == INVALID_FILE_ATTRIBUTES || !(attributes & FILE_ATTRIBUTE_DIRECTORY) ||
        (attributes & FILE_ATTRIBUTE_REPARSE_POINT))
        throw fs::filesystem_error("Expected a comparison directory inside WorldOverhaul", path,
                                   std::make_error_code(std::errc::invalid_argument));
}

struct Output {
    fs::path staged, destination, backup;
    bool existed{};
};
}

fs::path road_comparison_frame_name(unsigned column, GamePhase phase) {
    return std::string("viewer_") + poses.at(column) + "_" + game_phase_name(phase) + ".png";
}

void RoadComparison::CloseLock::operator()(void* handle) const noexcept { CloseHandle(handle); }

RoadComparison::RoadComparison(const fs::path& game_root, std::wstring_view name)
    : game_root_(fs::absolute(game_root)) {
    if (!valid_folder_name(name))
        throw std::invalid_argument("A comparison name must be one valid Windows folder name");
    const auto base = game_root_ / L"WorldOverhaul" / L"comparison";
    fs::create_directories(base);
    require_plain_directory(base);
    const auto folder = base / name;
    fs::create_directory(folder);
    require_plain_directory(folder);
    sheet_ = folder / L"viewer_sheet.png";

    const auto lock_path = folder / L".viewer-comparison.lock";
    const auto handle = CreateFileW(lock_path.c_str(), GENERIC_WRITE | DELETE, 0, nullptr, CREATE_NEW,
                                    FILE_ATTRIBUTE_TEMPORARY | FILE_FLAG_DELETE_ON_CLOSE, nullptr);
    if (handle == INVALID_HANDLE_VALUE)
        throw fs::filesystem_error("Cannot lock the comparison folder for capture", lock_path,
                                   std::error_code(GetLastError(), std::system_category()));
    lock_.reset(handle);

    GUID id{};
    wchar_t guid[39]{};
    if (FAILED(CoCreateGuid(&id)) || !StringFromGUID2(id, guid, 39))
        throw std::runtime_error("Cannot create a private comparison directory name");
    staging_ = folder / (std::wstring(L".viewer-") + guid);
    if (!fs::create_directory(staging_)) throw std::runtime_error("Comparison staging directory already exists");
}

RoadComparison::~RoadComparison() {
    std::error_code ignored;
    if (!preserve_staging_) fs::remove_all(staging_, ignored);
}

void RoadComparison::write_reports(const updater::Json& material, const updater::Json& frames,
                                   const fs::path& runtime_root, unsigned width, unsigned height) const {
    const auto card = sheet_.parent_path().filename();
    const auto bytes = card.u8string();
    const auto identity = comparison_road_identity(runtime_root, card.wstring());
    write_capture_json(staging_ / L"viewer_material.json",
                       comparison_material(material, std::string(bytes.begin(), bytes.end()), game_root_, identity));
    write_capture_json(staging_ / L"viewer_light.json", comparison_light(frames, width, height));
}

void RoadComparison::publish() {
    const auto folder = sheet_.parent_path();
    std::vector<Output> outputs;
    const auto prepare = [&](const fs::path& name) {
        Output entry{staging_ / name, folder / name, staging_ / (name.native() + L".before")};
        if (!fs::is_regular_file(entry.staged) || fs::file_size(entry.staged) == 0)
            throw fs::filesystem_error("Missing comparison render", entry.staged,
                                       std::make_error_code(std::errc::no_such_file_or_directory));
        const auto old = fs::symlink_status(entry.destination);
        if (fs::exists(old)) {
            if (!fs::is_regular_file(old))
                throw fs::filesystem_error("Cannot replace this comparison file", entry.destination,
                                           std::make_error_code(std::errc::invalid_argument));
            fs::copy_file(entry.destination, entry.backup);
            entry.existed = true;
        }
        outputs.push_back(std::move(entry));
    };
    const auto prepare_pair = [&](const fs::path& image) {
        prepare(fs::path(image).replace_extension(L".json"));
        prepare(image);
    };
    for (const auto& lighting : surface_sheet_phases)
        for (unsigned col = 0; col < poses.size(); ++col)
            prepare_pair(road_comparison_frame_name(col, lighting.phase));
    prepare_pair(sheet_.filename());
    prepare(L"viewer_material.json");
    prepare(L"viewer_light.json");

    size_t published = 0;
    for (const auto& output : outputs) {
        if (MoveFileExW(output.staged.c_str(), output.destination.c_str(),
                        MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)) {
            ++published;
            continue;
        }
        const std::error_code failure(GetLastError(), std::system_category());
        while (published) {
            const auto& prior = outputs[--published];
            const bool restored = prior.existed
                ? MoveFileExW(prior.backup.c_str(), prior.destination.c_str(),
                              MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)
                : DeleteFileW(prior.destination.c_str());
            if (!restored) preserve_staging_ = true;
        }
        if (preserve_staging_)
            throw fs::filesystem_error("Comparison rollback incomplete; previous files retained in staging",
                                       staging_, failure);
        throw fs::filesystem_error("Cannot publish comparison render", output.destination, failure);
    }
}
}
