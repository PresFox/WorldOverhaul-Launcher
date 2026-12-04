#pragma once
// Steam library integration for the Windows installer custom actions.
//
// The installer never writes Steam's files while the client is running, never
// touches an entry it cannot positively identify as its own, and keeps its
// durable identity in per-user state outside the WorldOverhaul runtime tree so a
// clean release does not destroy it. Everything here is offline and testable
// against synthetic fixtures; no live Steam state is required or modified.
#include "steam_vdf.hpp"
#include <cstdint>
#include <filesystem>
#include <map>
#include <string>
#include <vector>

namespace steam_integration {

namespace fs = std::filesystem;
using steam_vdf::Node;

// Minimal JSON tree, used for the owned-state file and the recovery journal.
struct Json {
    enum class Kind { Null, Boolean, Number, String, Array, Object } kind = Kind::Null;
    bool boolean = false;
    double number = 0;
    std::string text;
    std::vector<Json> items;
    std::vector<std::pair<std::string, Json>> members;

    static Json object();
    static Json array();
    static Json string(std::string value);
    static Json integer(long long value);
    const Json* member(const std::string& key) const;
    void set(const std::string& key, Json value);
    std::string string_or(const std::string& key, const std::string& fallback = {}) const;
    long long integer_or(const std::string& key, long long fallback = 0) const;
};
Json parse_json(const std::string& text);
std::string dump_json(const Json& value, int indent = 0);

std::string to_utf8(const std::wstring& text);
std::wstring to_wide(const std::string& text);
std::string sha256_file(const fs::path& path);
std::string sha256_bytes(const std::vector<uint8_t>& bytes);
std::string lower_ascii(std::string text);
// Comparison key for a path: lowercase, lexically normalised, no trailing separator.
std::string canonical_path(const fs::path& path);
std::vector<uint8_t> read_bytes(const fs::path& path);
void write_bytes(const fs::path& path, const std::vector<uint8_t>& bytes);

// --- shortcut catalogue ----------------------------------------------------
struct Catalogue {
    std::vector<Node> entries;
    std::vector<uint8_t> raw;
    bool exists = false;
    std::string hash;  // sha256 of raw, empty when absent
};
Catalogue load_catalogue(const fs::path& shortcuts);
std::string next_key(const std::vector<Node>& entries);
uint32_t unsigned_id(int32_t stored);
// Global shortcut ID unique among existing entries and the reserved base game ID.
int32_t allocate_id(const std::vector<Node>& entries, const std::string& seed);
constexpr int32_t base_game_id = 784150;
Node make_entry(const std::string& key, const fs::path& executable, const fs::path& start_directory,
                const std::string& name, const std::string& launch_options, const fs::path& icon,
                int32_t id);

// --- discovery -------------------------------------------------------------
struct Target {
    fs::path root;       // Steam client root (userdata/config owner)
    std::string account; // userdata directory name
    std::string label() const;
    fs::path userdata() const;
};
// Registry/standard Steam client roots on this machine, de-duplicated.
std::vector<fs::path> steam_roots();
// Per-account registration targets under the supplied roots (guided when >1).
std::vector<Target> registration_targets(const std::vector<fs::path>& roots);
// Candidate SOVIET64.exe paths: prior registrations, Steam manifests, standard folder.
std::vector<fs::path> detect_game_executables(const std::vector<std::string>& registered,
                                             const std::vector<fs::path>& roots);

// --- Steam client processes -----------------------------------------------
struct SteamProcess {
    unsigned long pid = 0;
    fs::path image;
};
// Only Steam processes of the current user whose image is the selected root's client.
std::vector<SteamProcess> running_steam(const fs::path& root);
std::size_t request_graceful_close(const std::vector<SteamProcess>& processes);
std::size_t force_close(const std::vector<SteamProcess>& processes);
bool wait_for_exit(const std::vector<SteamProcess>& processes, int seconds);

// --- restart gate ----------------------------------------------------------
// Make sure the selected client is running again after setup closed it. Neither
// a running process nor the account profile directory it leaves behind proves
// that Steam finished signing in - both survive an earlier session - so this
// never reports readiness from them. `ok` says the client is running again;
// `ready` stays false and the caller confirms sign-in with the player.
struct LaunchOutcome {
    bool ok = false;      // the selected client is running again
    bool ready = false;   // positively confirmed signed in (never claimed here)
    std::string message;
};
LaunchOutcome restart_steam(const Target& target, int seconds);

// --- five artwork slots ---------------------------------------------------
std::vector<std::string> artwork_slots();  // logical source names, stable order
std::string artwork_destination(const std::string& logical, uint32_t id);

// --- owned state ----------------------------------------------------------
struct StateEntry {
    std::string root;
    std::string account;
    std::string launcher;                       // canonical owned executable path
    std::string name;
    int32_t id = 0;
    std::string catalogue;                      // sha256 of our last written catalogue
    std::map<std::string, std::string> artwork; // destination file name -> installed hash
    // Field values this installer last wrote. A user edit is detected by the
    // current value differing from the recorded one, and is then preserved.
    std::map<std::string, std::string> fields;
};
struct State {
    std::vector<StateEntry> entries;
    StateEntry* find(const std::string& root, const std::string& account, const std::string& launcher);
};
State load_state(const fs::path& file);
void save_state(const fs::path& file, const State& state);

struct Install {
    fs::path launcher;
    fs::path start_dir;
    fs::path artwork_dir;
    std::string name = "WorldOverhaul";
    std::string launch_options;
};
struct Outcome {
    bool ok = false;
    bool changed = false;
    std::string message;
};

// Stages, rechecks and atomically replaces the catalogue and artwork, then
// verifies the result. Failure leaves the previous files and a usable install.
Outcome register_shortcut(const Target& target, const Install& install, const fs::path& state_file,
                          const fs::path& backup_dir, bool restore_artwork);
// Removal matches root, account and the exact launcher so a second
// installation's shortcut is never selected or deleted.
Outcome remove_shortcut(const Target& target, const fs::path& launcher, const fs::path& state_file,
                        const fs::path& backup_dir);
// Finishes or reports an interrupted earlier write; safe to call with no journal.
Outcome recover(const fs::path& journal);
// Scoped recovery refuses a journal that names another state file, another
// Steam root, or a non-userdata catalogue/artwork path.
Outcome recover_scoped(const fs::path& journal, const fs::path& expected_state_file,
                       const std::vector<fs::path>& allowed_roots);
std::string journal_path(const fs::path& state_file);
// The Steam client root a recovery journal targets, when the journal is legible
// and names a <root>/userdata/<account>/config/shortcuts.vdf path. Empty for an
// absent, unreadable or unrecognised journal, so a misdirected journal can never
// widen the set of clients an uninstall is allowed to touch.
fs::path journal_target_root(const fs::path& journal);

}  // namespace steam_integration