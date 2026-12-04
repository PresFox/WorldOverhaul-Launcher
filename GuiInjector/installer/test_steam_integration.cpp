// Offline tests for the Steam catalogue, discovery and owned-state transactions.
// Every fixture lives in a freshly created directory; no Steam client, Steam
// account, network or game process is involved.
#include "steam_integration.hpp"
#include "steam_vdf.hpp"
#include <windows.h>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <chrono>
#include <stdexcept>
#include <string>
#include <thread>
#include <vector>

namespace fs = std::filesystem;
namespace si = steam_integration;
namespace sv = steam_vdf;

void require(bool value, const char* why) { if (!value) throw std::runtime_error(why); }
void require(bool value, const std::string& why) { if (!value) throw std::runtime_error(why); }

void write_file(const fs::path& path, const std::string& text) {
    fs::create_directories(path.parent_path());
    std::ofstream stream(path, std::ios::binary | std::ios::trunc);
    stream << text;
}

bool node_equal(const sv::Node& a, const sv::Node& b) {
    if (a.key != b.key || a.type != b.type) return false;
    if (a.type == sv::Type::String && a.string != b.string) return false;
    if (a.type == sv::Type::Int32 && a.integer != b.integer) return false;
    if (a.children.size() != b.children.size()) return false;
    for (size_t i = 0; i < a.children.size(); ++i)
        if (!node_equal(a.children[i], b.children[i])) return false;
    return true;
}

const sv::Node* entry_for(const std::vector<sv::Node>& entries, int32_t id) {
    for (const auto& entry : entries) {
        int32_t value = 0;
        if (sv::int_of(entry.children, "appid", value) && si::unsigned_id(value) == si::unsigned_id(id)) return &entry;
    }
    return nullptr;
}

void test_binary_vdf() {
    std::vector<sv::Node> entries;
    sv::Node unrelated = sv::Node::object("0");
    unrelated.children.push_back(sv::Node::number("appid", 42));
    unrelated.children.push_back(sv::Node::text("AppName", "User's own game"));
    unrelated.children.push_back(sv::Node::text("Exe", "\"C:\\Games\\Other\\other.exe\""));
    unrelated.children.push_back(sv::Node::text("CustomField", "kept"));
    unrelated.children.push_back(sv::Node::number("CustomNumber", -7));
    sv::Node nested = sv::Node::object("tags");
    nested.children.push_back(sv::Node::text("0", "favourites"));
    unrelated.children.push_back(nested);
    entries.push_back(unrelated);
    entries.push_back(si::make_entry("1", "C:\\Games\\WorldOverhaul\\worldOverhaul.exe",
                                     "C:\\Games\\WorldOverhaul", "WorldOverhaul", "", "C:\\icon.png", -12345));

    const std::vector<uint8_t> bytes = sv::serialize(entries);
    const std::vector<sv::Node> parsed = sv::parse(bytes);
    require(parsed.size() == 2, "both entries must round trip");
    require(node_equal(parsed[0], unrelated), "unrelated entry must survive byte-for-byte");
    require(sv::serialize(parsed) == bytes, "parse/serialize must be byte identical");
    require(sv::text_of(parsed[0].children, "CustomField") != nullptr, "unknown supported fields are preserved");

    bool rejected = false;
    try { sv::parse({}); } catch (const sv::Error&) { rejected = true; }
    require(rejected, "an empty catalogue must be rejected");
    rejected = false;
    try {
        std::vector<uint8_t> wrong = {0x00};
        const std::string key = "notshortcuts";
        wrong.insert(wrong.end(), key.begin(), key.end());
        wrong.push_back(0);
        wrong.push_back(0x08);
        sv::parse(wrong);
    } catch (const sv::Error&) { rejected = true; }
    require(rejected, "a foreign root key must be rejected");
    rejected = false;
    try {
        std::vector<uint8_t> unsupported = {0x00, 's', 'h', 'o', 'r', 't', 'c', 'u', 't', 's', 0, 0x07};
        sv::parse(unsupported);
    } catch (const sv::Error&) { rejected = true; }
    require(rejected, "unsupported value types must abort parsing");
    rejected = false;
    try { sv::parse({0x00, 's', 'h', 'o', 'r', 't', 'c', 'u', 't', 's', 0, 0x01}); } catch (const sv::Error&) { rejected = true; }
    require(rejected, "a truncated catalogue must be rejected");

    require(sv::crc32("abc") == 0x352441C2u, "CRC-32 must match the IEEE vector");
    require(sv::crc32("") == 0u, "CRC-32 of the empty string is zero");
}

void test_ids_and_artwork() {
    std::vector<sv::Node> entries;
    entries.push_back(sv::Node::object("0"));
    entries.back().children.push_back(sv::Node::number("appid", static_cast<int32_t>(0x80000001u)));
    entries.back().children.push_back(sv::Node::text("Exe", "\"C:\\a.exe\""));
    const int32_t first = si::allocate_id(entries, "C:\\game\\worldOverhaul.exe");
    const int32_t second = si::allocate_id(entries, "C:\\game\\worldOverhaul.exe");
    require(first == second, "allocation must be stable for one installation");
    require(si::unsigned_id(first) != 0x80000001u, "an allocated id must avoid existing entries");
    require(si::unsigned_id(first) != static_cast<uint32_t>(si::base_game_id), "the base game id is reserved");
    require((si::unsigned_id(first) & 0x80000000u) != 0, "allocated ids use the unsigned shortcut range");
    require(si::unsigned_id(static_cast<int32_t>(0x80000001u)) == 0x80000001u, "unsigned ids survive storage");
    require(si::next_key(entries) == "1", "the next catalogue key follows the highest numeric key");

    require(si::artwork_destination("cover", 5) == "5p.png", "cover grid name");
    require(si::artwork_destination("landscape", 5) == "5.png", "landscape grid name");
    require(si::artwork_destination("hero", 5) == "5_hero.png", "hero grid name");
    require(si::artwork_destination("logo", 5) == "5_logo.png", "logo grid name");
    require(si::artwork_destination("icon", 5) == "5_icon.png", "icon grid name");
    require(si::artwork_slots().size() == 5, "five artwork slots are bundled");
    const uint32_t big = 0x8000ABCDu;
    require(si::artwork_destination("cover", big) == "2147527629p.png", "grid names use the unsigned shortcut id");
}

si::Install make_install(const fs::path& root) {
    si::Install install;
    install.launcher = root / L"WorldOverhaul" / L"worldOverhaul.exe";
    install.start_dir = root / L"WorldOverhaul";
    install.artwork_dir = root / L"artwork";
    write_file(install.launcher, "fixture launcher, never executed");
    for (const std::string& slot : si::artwork_slots()) write_file(install.artwork_dir / (slot + ".png"), "art-" + slot);
    return install;
}

void test_registration_transactions() {
    const fs::path root = fs::current_path() / L"steam-fixture-root";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    si::Target target{root / L"steam", "12345"};
    const fs::path config = target.userdata() / L"config";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";

    // An unrelated user shortcut with an unrecognised-but-supported field.
    std::vector<sv::Node> initial;
    initial.push_back(sv::Node::object("0"));
    initial.back().children.push_back(sv::Node::number("appid", 99));
    initial.back().children.push_back(sv::Node::text("AppName", "User game \u00e9"));
    initial.back().children.push_back(sv::Node::text("Exe", "\"C:\\Other\\game.exe\""));
    initial.back().children.push_back(sv::Node::text("Unknown", "keep me"));
    si::write_bytes(config / L"shortcuts.vdf", sv::serialize(initial));
    const std::vector<sv::Node> original = sv::parse(si::read_bytes(config / L"shortcuts.vdf"));

    si::Catalogue absent = si::load_catalogue(root / L"missing" / L"shortcuts.vdf");
    require(!absent.exists && absent.hash.empty(), "an absent catalogue is reported as absent");

    si::Outcome first = si::register_shortcut(target, install, state_file, backup_dir, false);
    require(first.ok, "registration must succeed: " + first.message);
    require(first.changed, "the first registration changes the catalogue");
    si::Catalogue after = si::load_catalogue(config / L"shortcuts.vdf");
    require(after.exists && after.entries.size() == 2, "the new shortcut is appended");
    require(node_equal(after.entries[0], original[0]), "an unrelated entry is preserved in place");
    si::State state = si::load_state(state_file);
    require(state.entries.size() == 1, "ownership is recorded once");
    const int32_t id = state.entries[0].id;
    require(entry_for(after.entries, id) != nullptr, "the recorded id is present in the catalogue");
    require(after.hash == state.entries[0].catalogue, "the recorded catalogue hash matches the written file");
    const std::string* exe = sv::text_of(entry_for(after.entries, id)->children, "Exe");
    require(exe && si::lower_ascii(*exe).find("worldoverhaul.exe") != std::string::npos, "the shortcut targets the launcher");

    // Idempotent re-registration.
    si::Outcome second = si::register_shortcut(target, install, state_file, backup_dir, false);
    require(second.ok && !second.changed, "re-registering an unchanged installation is a no-op");
    require(si::load_catalogue(config / L"shortcuts.vdf").hash == after.hash, "the catalogue is untouched");

    // A user rename is preserved across an update.
    sv::Node* renamed = const_cast<sv::Node*>(entry_for(after.entries, id));
    sv::write_text(renamed->children, "AppName", "My WorldOverhaul");
    si::write_bytes(config / L"shortcuts.vdf", sv::serialize(after.entries));
    si::Outcome third = si::register_shortcut(target, install, state_file, backup_dir, false);
    require(third.ok, "updating a renamed entry succeeds: " + third.message);
    const si::Catalogue renamed_catalogue = si::load_catalogue(config / L"shortcuts.vdf");
    const sv::Node* updated = entry_for(renamed_catalogue.entries, id);
    const std::string* name = updated ? sv::text_of(updated->children, "AppName") : nullptr;
    require(name && *name == "My WorldOverhaul", "the user's chosen name is preserved");
    require(renamed_catalogue.entries.size() == 2, "no duplicate entry is created");

    // User artwork is preserved unless the caller asks to restore it.
    const fs::path grid = target.userdata() / L"config" / L"grid";
    const fs::path installed_icon = grid / (std::to_string(si::unsigned_id(id)) + "_icon.png");
    si::write_bytes(installed_icon, std::vector<uint8_t>{'u', 's', 'e', 'r'});
    si::Outcome fourth = si::register_shortcut(target, install, state_file, backup_dir, false);
    require(fourth.ok, "re-registration with user artwork succeeds: " + fourth.message);
    require(si::read_bytes(installed_icon) == std::vector<uint8_t>({'u', 's', 'e', 'r'}), "user artwork survives an update");
    si::Outcome restored = si::register_shortcut(target, install, state_file, backup_dir, true);
    require(restored.ok, "an explicit restore replaces the artwork: " + restored.message);
    require(si::read_bytes(installed_icon) != std::vector<uint8_t>({'u', 's', 'e', 'r'}), "restore writes the bundled artwork");

    // Removal drops only the owned entry and keeps everything else.
    si::Outcome removed = si::remove_shortcut(target, install.launcher, state_file, backup_dir);
    require(removed.ok && removed.changed, "removal must succeed: " + removed.message);
    si::Catalogue leftovers = si::load_catalogue(config / L"shortcuts.vdf");
    require(leftovers.entries.size() == 1 && node_equal(leftovers.entries[0], original[0]),
            "removal leaves unrelated entries untouched");
    require(si::load_state(state_file).entries.empty(), "ownership is cleared after removal");
    require(!fs::exists(installed_icon), "owned artwork is removed with the shortcut");

    // A shortcut the user repointed must not be deleted.
    si::Outcome again = si::register_shortcut(target, install, state_file, backup_dir, false);
    require(again.ok, "re-registration before the ownership test succeeds: " + again.message);
    si::Catalogue current = si::load_catalogue(config / L"shortcuts.vdf");
    const int32_t second_id = si::load_state(state_file).entries[0].id;
    sv::Node* repointed = const_cast<sv::Node*>(entry_for(current.entries, second_id));
    sv::write_text(repointed->children, "Exe", "\"C:\\SomewhereElse\\other.exe\"");
    si::write_bytes(config / L"shortcuts.vdf", sv::serialize(current.entries));
    si::Outcome protected_removal = si::remove_shortcut(target, install.launcher, state_file, backup_dir);
    require(protected_removal.ok && !protected_removal.changed, "a repointed entry is not removed");
    require(entry_for(si::load_catalogue(config / L"shortcuts.vdf").entries, second_id) != nullptr,
            "the repointed shortcut is left in place");

    fs::remove_all(root);
}

void test_ownership_guards() {
    const fs::path root = fs::current_path() / L"steam-guard-root";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    si::Target target{root / L"steam", "4242"};
    const fs::path config = target.userdata() / L"config";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";

    // The state file still claims this id, but the catalogue entry now points
    // at somebody else's program. Writing over it would hijack an unrelated
    // shortcut, so the whole write is refused and nothing is touched.
    si::State claimed;
    si::StateEntry recorded;
    recorded.root = si::canonical_path(target.root);
    recorded.account = "4242";
    recorded.launcher = si::canonical_path(install.launcher);
    recorded.name = "WorldOverhaul";
    recorded.id = 4321;
    recorded.catalogue = "0";
    claimed.entries.push_back(recorded);
    si::save_state(state_file, claimed);

    std::vector<sv::Node> occupied;
    occupied.push_back(si::make_entry("0", L"C:\\Other\\other.exe", L"C:\\Other", "Somebody else", "",
                                      L"C:\\other-icon.png", 4321));
    si::write_bytes(config / L"shortcuts.vdf", sv::serialize(occupied));
    const std::vector<uint8_t> before = si::read_bytes(config / L"shortcuts.vdf");

    si::Outcome refused = si::register_shortcut(target, install, state_file, backup_dir, false);
    require(!refused.ok, "a shortcut id that now belongs to another program is never retargeted");
    require(si::read_bytes(config / L"shortcuts.vdf") == before, "the unrelated shortcut is left untouched");
    const si::State unchanged = si::load_state(state_file);
    require(unchanged.entries.size() == 1 && unchanged.entries[0].id == 4321, "ownership is unchanged after a refusal");
    require(!fs::exists(si::to_wide(si::journal_path(state_file))), "a refused write leaves no journal");

    fs::remove_all(root);
}

void test_user_edits_preserved() {
    const fs::path root = fs::current_path() / L"steam-edits-root";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    si::Target target{root / L"steam", "5150"};
    const fs::path config = target.userdata() / L"config";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";

    // A shortcut the player built by hand from our launcher: the same
    // executable, their own name. It is never adopted, renamed or replaced.
    std::vector<sv::Node> manual;
    manual.push_back(si::make_entry("0", install.launcher, install.start_dir, "My own launcher", "", "", 777));
    si::write_bytes(config / L"shortcuts.vdf", sv::serialize(manual));

    si::Outcome added = si::register_shortcut(target, install, state_file, backup_dir, false);
    require(added.ok, "registration beside a player-made shortcut succeeds: " + added.message);
    const si::Catalogue after = si::load_catalogue(config / L"shortcuts.vdf");
    require(after.entries.size() == 2, "the player's shortcut is kept and a fresh entry is added");
    const sv::Node* kept = entry_for(after.entries, 777);
    const std::string* kept_name = kept ? sv::text_of(kept->children, "AppName") : nullptr;
    require(kept_name && *kept_name == "My own launcher", "the player's shortcut keeps its own name");
    const int32_t id = si::load_state(state_file).entries[0].id;
    require(si::unsigned_id(id) != 777u, "the new shortcut uses its own id");

    // The player's own icon and launch options on the owned shortcut survive an
    // update that wants to write different values of both.
    si::Catalogue owned = si::load_catalogue(config / L"shortcuts.vdf");
    sv::Node* entry = const_cast<sv::Node*>(entry_for(owned.entries, id));
    require(entry != nullptr, "the owned entry is present before the edit");
    sv::write_text(entry->children, "icon", "C:\\My Icons\\custom.png");
    sv::write_text(entry->children, "LaunchOptions", "-windowed");
    si::write_bytes(config / L"shortcuts.vdf", sv::serialize(owned.entries));

    si::Install updated_install = install;
    updated_install.launch_options = "-force-d3d11";
    si::Outcome updated = si::register_shortcut(target, updated_install, state_file, backup_dir, false);
    require(updated.ok, "an update over player edits succeeds: " + updated.message);
    const si::Catalogue reloaded = si::load_catalogue(config / L"shortcuts.vdf");
    const sv::Node* current = entry_for(reloaded.entries, id);
    require(current != nullptr, "the owned entry survives the update");
    const std::string* icon = current ? sv::text_of(current->children, "icon") : nullptr;
    const std::string* options = current ? sv::text_of(current->children, "LaunchOptions") : nullptr;
    require(icon && *icon == "C:\\My Icons\\custom.png", "the player's custom icon is preserved");
    require(options && *options == "-windowed", "the player's launch options are preserved");

    // Repeated updates never adopt those preserved values as this installer's
    // own and therefore never overwrite them on a later run.
    si::Outcome repeated = si::register_shortcut(target, updated_install, state_file, backup_dir, false);
    require(repeated.ok, "a repeated update succeeds: " + repeated.message);
    const si::Catalogue again = si::load_catalogue(config / L"shortcuts.vdf");
    const sv::Node* stable = entry_for(again.entries, id);
    const std::string* stable_icon = stable ? sv::text_of(stable->children, "icon") : nullptr;
    const std::string* stable_options = stable ? sv::text_of(stable->children, "LaunchOptions") : nullptr;
    require(stable_icon && *stable_icon == "C:\\My Icons\\custom.png", "the custom icon survives repeated updates");
    require(stable_options && *stable_options == "-windowed", "the launch options survive repeated updates");

    fs::remove_all(root);
}

void test_removal_identity() {
    const fs::path root = fs::current_path() / L"steam-removal-root";
    fs::remove_all(root);
    const si::Install first = make_install(root / L"instance-one");
    const si::Install second = make_install(root / L"instance-two");
    si::Target target{root / L"steam", "6161"};
    const fs::path config = target.userdata() / L"config";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";

    require(si::register_shortcut(target, first, state_file, backup_dir, false).ok, "the first installation registers");
    require(si::register_shortcut(target, second, state_file, backup_dir, false).ok, "the second installation registers");
    const si::State both = si::load_state(state_file);
    require(both.entries.size() == 2, "both installations are recorded separately");
    int32_t first_id = 0;
    for (const si::StateEntry& entry : both.entries)
        if (entry.launcher == si::canonical_path(first.launcher)) first_id = entry.id;
    require(first_id != 0, "the first installation keeps its own id");
    require(si::load_catalogue(config / L"shortcuts.vdf").entries.size() == 2, "both shortcuts are in the catalogue");

    si::Outcome removed = si::remove_shortcut(target, second.launcher, state_file, backup_dir);
    require(removed.ok && removed.changed, "removing one installation succeeds: " + removed.message);
    const si::Catalogue left = si::load_catalogue(config / L"shortcuts.vdf");
    require(left.entries.size() == 1, "exactly one shortcut is removed");
    require(entry_for(left.entries, first_id) != nullptr, "the other installation's shortcut is untouched");
    const si::State remaining = si::load_state(state_file);
    require(remaining.entries.size() == 1 && remaining.entries[0].id == first_id,
            "only the selected installation's ownership record is cleared");

    // A launcher that was never recorded removes nothing at all.
    si::Outcome unknown = si::remove_shortcut(target, root / L"instance-three" / L"worldOverhaul.exe", state_file,
                                              backup_dir);
    require(unknown.ok && !unknown.changed, "an unrecorded launcher removes nothing");
    require(si::load_state(state_file).entries.size() == 1, "the remaining ownership record is kept");

    // Removing the last installation also clears its owned artwork.
    const fs::path icon = target.userdata() / L"config" / L"grid" /
                          (std::to_wstring(si::unsigned_id(first_id)) + L"_icon.png");
    require(fs::is_regular_file(icon), "the owned artwork is installed");
    si::Outcome last = si::remove_shortcut(target, first.launcher, state_file, backup_dir);
    require(last.ok && last.changed, "removing the last installation succeeds: " + last.message);
    require(si::load_catalogue(config / L"shortcuts.vdf").entries.empty(), "the catalogue is empty afterwards");
    require(si::load_state(state_file).entries.empty(), "ownership is cleared afterwards");
    require(!fs::exists(icon), "the owned artwork is removed with the shortcut");

    fs::remove_all(root);
}

void test_recovery_reconciliation() {
    const fs::path root = fs::current_path() / L"steam-recovery-reconcile";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    si::Target target{root / L"steam", "9090"};
    const fs::path config = target.userdata() / L"config";
    const fs::path grid = config / L"grid";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";
    const fs::path journal = si::to_wide(si::journal_path(state_file));

    // A write that replaced the catalogue but not the artwork and died before
    // ownership was recorded: recovery restores the catalogue from its backup
    // and leaves the untouched artwork exactly as it was.
    std::vector<sv::Node> original;
    original.push_back(si::make_entry("0", L"C:\\Games\\other.exe", L"C:\\Games", "Other", "", L"C:\\icon.png", 5));
    const std::vector<uint8_t> original_bytes = sv::serialize(original);
    const std::string original_hash = si::sha256_bytes(original_bytes);
    std::vector<sv::Node> replaced = original;
    replaced.push_back(si::make_entry("1", install.launcher, install.start_dir, "WorldOverhaul", "", "", 6));
    const std::vector<uint8_t> replaced_bytes = sv::serialize(replaced);
    const std::string replaced_hash = si::sha256_bytes(replaced_bytes);

    fs::create_directories(backup_dir);
    const fs::path catalogue_backup = backup_dir / L"shortcuts.vdf.bak";
    si::write_bytes(catalogue_backup, original_bytes);
    si::write_bytes(config / L"shortcuts.vdf", replaced_bytes);  // the applied half

    const fs::path icon = grid / L"6_icon.png";
    si::write_bytes(icon, std::vector<uint8_t>{'o', 'l', 'd'});
    const std::string icon_hash = si::sha256_file(icon);

    si::Json document = si::Json::object();
    document.set("schema", si::Json::integer(1));
    document.set("operation", si::Json::string("register"));
    document.set("state", si::Json::string(si::to_utf8(state_file.native())));
    document.set("statePrevious", si::Json::string(""));
    document.set("catalogue", si::Json::string(si::to_utf8((config / L"shortcuts.vdf").native())));
    document.set("previous", si::Json::string(original_hash));
    document.set("target", si::Json::string(replaced_hash));
    document.set("backup", si::Json::string(si::to_utf8(catalogue_backup.native())));
    si::Json artwork = si::Json::array();
    si::Json item = si::Json::object();
    item.set("path", si::Json::string(si::to_utf8(icon.native())));
    item.set("previous", si::Json::string(icon_hash));
    item.set("target", si::Json::string("not-written-yet"));
    item.set("backup", si::Json::string(""));
    artwork.items.push_back(item);
    document.set("artwork", artwork);
    const std::string document_text = si::dump_json(document, 2);
    si::write_bytes(journal, std::vector<uint8_t>(document_text.begin(), document_text.end()));

    si::Outcome rolled_back = si::recover(journal);
    require(rolled_back.ok && rolled_back.changed, "a partial write is rolled back: " + rolled_back.message);
    require(si::sha256_file(config / L"shortcuts.vdf") == original_hash, "the catalogue is restored from its backup");
    require(si::sha256_file(icon) == icon_hash, "the untouched artwork stays as it was");
    require(!fs::exists(journal), "the journal is cleared after the rollback");
    require(si::load_state(state_file).entries.empty(), "no ownership is recorded for a rolled back write");

    // The same journal against a catalogue that somebody else changed is left
    // for review instead of being overwritten.
    si::write_bytes(config / L"shortcuts.vdf", sv::serialize({}));
    const std::vector<uint8_t> foreign = si::read_bytes(config / L"shortcuts.vdf");
    si::write_bytes(journal, std::vector<uint8_t>(document_text.begin(), document_text.end()));
    si::Outcome left_for_review = si::recover(journal);
    require(!left_for_review.ok, "an unowned change stops recovery");
    require(fs::exists(journal), "the journal is kept when nothing can be reconciled");
    require(si::read_bytes(config / L"shortcuts.vdf") == foreign, "the foreign catalogue is never overwritten");

    // An interrupted removal whose files are already gone only needs the
    // ownership record cleared.
    fs::remove_all(root);
    const fs::path removal_state = root / L"state" / L"steam-integration.json";
    const fs::path removal_journal = si::to_wide(si::journal_path(removal_state));
    fs::create_directories(config);
    const std::vector<uint8_t> own_bytes =
        sv::serialize({si::make_entry("0", install.launcher, install.start_dir, "WorldOverhaul", "", "", 606)});
    const std::vector<uint8_t> without_entry = sv::serialize({});
    si::write_bytes(config / L"shortcuts.vdf", without_entry);

    si::State claimed;
    si::StateEntry owned;
    owned.root = si::canonical_path(target.root);
    owned.account = target.account;
    owned.launcher = si::canonical_path(install.launcher);
    owned.name = "WorldOverhaul";
    owned.id = 606;
    owned.catalogue = si::sha256_bytes(own_bytes);
    claimed.entries.push_back(owned);
    si::save_state(removal_state, claimed);

    si::Json removal = si::Json::object();
    removal.set("schema", si::Json::integer(1));
    removal.set("operation", si::Json::string("remove"));
    removal.set("state", si::Json::string(si::to_utf8(removal_state.native())));
    removal.set("statePrevious", si::Json::string(si::sha256_file(removal_state)));
    removal.set("catalogue", si::Json::string(si::to_utf8((config / L"shortcuts.vdf").native())));
    removal.set("previous", si::Json::string(owned.catalogue));
    removal.set("target", si::Json::string(si::sha256_bytes(without_entry)));
    removal.set("backup", si::Json::string(""));
    si::Json record = si::Json::object();
    record.set("root", si::Json::string(owned.root));
    record.set("account", si::Json::string(owned.account));
    record.set("launcher", si::Json::string(owned.launcher));
    record.set("name", si::Json::string(owned.name));
    record.set("id", si::Json::integer(owned.id));
    record.set("catalogue", si::Json::string(owned.catalogue));
    removal.set("entry", record);
    removal.set("artwork", si::Json::array());
    const std::string removal_text = si::dump_json(removal, 2);
    si::write_bytes(removal_journal, std::vector<uint8_t>(removal_text.begin(), removal_text.end()));

    si::Outcome finished_removal = si::recover(removal_journal);
    require(finished_removal.ok && finished_removal.changed, "an applied removal is finished: " + finished_removal.message);
    require(!fs::exists(removal_journal), "the removal journal is cleared");
    require(si::load_state(removal_state).entries.empty(), "the ownership record is cleared");

    fs::remove_all(root);
}

void test_process_guards() {
    // An unknown client root must never be reported as "Steam is closed".
    bool refused = false;
    try { si::running_steam(fs::path()); } catch (const std::exception&) { refused = true; }
    require(refused, "an unknown Steam root fails closed instead of reporting no processes");
    // Empty work lists never ask a client to close and never terminate anything.
    require(si::request_graceful_close({}) == 0, "no graceful close is attempted without a verified client");
    require(si::force_close({}) == 0, "no forced close is attempted without a verified client");
}

void test_malformed_and_recovery() {
    const fs::path root = fs::current_path() / L"steam-recovery-root";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    si::Target target{root / L"steam", "777"};
    const fs::path config = target.userdata() / L"config";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";
    fs::create_directories(config);
    si::write_bytes(config / L"shortcuts.vdf", std::vector<uint8_t>{0x00, 'x', 0x00, 0x07});

    si::Outcome refused = si::register_shortcut(target, install, state_file, backup_dir, false);
    require(!refused.ok, "a malformed catalogue is refused");
    require(sv::serialize({}) != si::read_bytes(config / L"shortcuts.vdf"), "the malformed file is left unchanged");

    si::Outcome no_journal = si::recover(root / L"state" / L"absent.journal");
    require(no_journal.ok, "recovery without a journal is a no-op");

    // A journal whose target hash matches the catalogue finalizes ownership.
    si::write_bytes(config / L"shortcuts.vdf", sv::serialize({}));
    std::vector<sv::Node> entries;
    entries.push_back(si::make_entry("0", install.launcher, install.start_dir, "WorldOverhaul", "",
                                     target.userdata() / L"config" / L"grid" / L"1_icon.png", 555));
    const std::vector<uint8_t> bytes = sv::serialize(entries);
    si::write_bytes(config / L"shortcuts.vdf", bytes);
    si::Json entry = si::Json::object();
    entry.set("root", si::Json::string(si::canonical_path(target.root)));
    entry.set("account", si::Json::string("777"));
    entry.set("launcher", si::Json::string(si::canonical_path(install.launcher)));
    entry.set("name", si::Json::string("WorldOverhaul"));
    entry.set("id", si::Json::integer(555));
    entry.set("catalogue", si::Json::string(si::sha256_bytes(bytes)));
    si::Json document = si::Json::object();
    document.set("state", si::Json::string(si::to_utf8(state_file.native())));
    document.set("catalogue", si::Json::string(si::to_utf8((config / L"shortcuts.vdf").native())));
    document.set("previous", si::Json::string(""));
    document.set("target", si::Json::string(si::sha256_bytes(bytes)));
    document.set("entry", entry);
    const fs::path journal = root / L"state" / L"steam-integration.json.journal";
    const std::string text = si::dump_json(document, 2);
    si::write_bytes(journal, std::vector<uint8_t>(text.begin(), text.end()));
    si::Outcome finished = si::recover(journal);
    require(finished.ok && finished.changed, "recovery finalizes a completed write: " + finished.message);
    require(si::load_state(state_file).entries.size() == 1, "recovery restores ownership");
    require(!fs::exists(journal), "the journal is cleared after recovery");

    fs::remove_all(root);
}

void test_discovery() {
    const fs::path root = fs::current_path() / L"steam-discovery-root";
    fs::remove_all(root);
    const fs::path steam = root / L"Steam library \u00e9";
    const fs::path extra = root / L"External disk";
    const fs::path apps = extra / L"steamapps";
    fs::create_directories(steam / L"steamapps");
    fs::create_directories(apps / L"common" / L"SovietRepublic");
    write_file(apps / L"common" / L"SovietRepublic" / L"SOVIET64.exe", "game");
    write_file(steam / L"steamapps" / L"libraryfolders.vdf",
               "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"" + extra.string() + "\"\n\t}\n}\n");
    write_file(apps / L"appmanifest_784150.acf",
               "\"AppState\"\n{\n\t\"appid\"\t\t\"784150\"\n\t\"installdir\"\t\t\"SovietRepublic\"\n}\n");
    fs::create_directories(steam / L"userdata" / L"111");
    fs::create_directories(steam / L"userdata" / L"222");
    fs::create_directories(steam / L"userdata" / L"notauser");

    std::vector<si::Target> targets = si::registration_targets({steam});
    require(targets.size() == 2, "each numeric Steam account is a registration target");
    require(targets[0].account == "111" && targets[1].account == "222", "accounts are reported in order");
    require(targets[0].userdata() == steam / L"userdata" / L"111", "the userdata path is derived from the account");

    const fs::path prior = root / L"Previous install" / L"SOVIET64.exe";
    write_file(prior, "game");
    std::vector<fs::path> found = si::detect_game_executables({si::to_utf8(prior.native())}, {steam});
    require(found.size() == 2, "the prior path and the manifest location are both found");
    require(found[0] == prior, "the prior registration is preferred first");
    bool manifest_seen = false;
    for (const auto& path : found) if (path.filename() == L"SOVIET64.exe") manifest_seen = true;
    require(manifest_seen, "the manifest install directory is detected");

    std::vector<fs::path> none = si::detect_game_executables({}, {root / L"nothing here"});
    require(none.empty(), "an unknown root yields no candidates");

    fs::remove_all(root);
}

// --- synthetic Steam client used by the restart-gate tests -----------------
// The gate has to be exercised with a process whose image really is
// <root>\\steam.exe. The image is the system command interpreter, linked (or
// copied) into the fixture root and kept alive by an open pipe. No Steam code,
// account or client state is involved, and the helper is terminated afterwards.
fs::path system_command() {
    wchar_t buffer[MAX_PATH] = {0};
    const UINT length = GetSystemDirectoryW(buffer, MAX_PATH);
    require(length > 0 && length < MAX_PATH, "the system directory is available");
    return fs::path(std::wstring(buffer, length)) / L"cmd.exe";
}

bool stage_client_image(const fs::path& source, const fs::path& destination) {
    std::error_code error;
    fs::create_hard_link(source, destination, error);
    if (!error) return true;
    error.clear();
    fs::copy_file(source, destination, fs::copy_options::overwrite_existing, error);
    return !error;
}

// Windows silently redirects some directories -- a packaged app's
// %LOCALAPPDATA% is mapped into its package cache, for example. A child process
// is then reported by QueryFullProcessImageNameW under that physical path, which
// no longer matches the logical path a fixture anchored on, and the process
// seams below would stop recognising their own synthetic client. Resolving the
// sandbox once makes that a clear, immediate report instead of a timeout in the
// middle of a test.
fs::path physical_path(const fs::path& directory) {
    HANDLE handle = CreateFileW(directory.c_str(), 0, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                                nullptr, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, nullptr);
    if (handle == INVALID_HANDLE_VALUE) return {};
    std::vector<wchar_t> buffer(32768);
    const DWORD length = GetFinalPathNameByHandleW(handle, buffer.data(),
                                                   static_cast<DWORD>(buffer.size()),
                                                   FILE_NAME_NORMALIZED | VOLUME_NAME_DOS);
    CloseHandle(handle);
    if (length == 0 || length >= buffer.size()) return {};
    // GetFinalPathNameByHandleW always prefixes a device path with the \\?\\ device prefix, and
    // the seam compares plain paths, so strip the prefix (and unmangle UNC).
    std::wstring text(buffer.data(), length);
    if (text.rfind(L"\\\\?\\UNC\\", 0) == 0) text = L"\\\\" + text.substr(8);
    else if (text.rfind(L"\\\\?\\", 0) == 0) text = text.substr(4);
    return fs::path(text);
}

struct ChildProcess {
    HANDLE process = nullptr;
    HANDLE write_end = nullptr;
    ~ChildProcess() { stop(); }
    void stop() {
        if (process) {
            TerminateProcess(process, 0);
            WaitForSingleObject(process, 5000);
            CloseHandle(process);
            process = nullptr;
        }
        if (write_end) { CloseHandle(write_end); write_end = nullptr; }
    }
};

void spawn_synthetic_client(const fs::path& executable, const fs::path& working_directory, ChildProcess& child) {
    SECURITY_ATTRIBUTES attributes{};
    attributes.nLength = sizeof(attributes);
    attributes.bInheritHandle = TRUE;
    HANDLE read_end = nullptr;
    require(CreatePipe(&read_end, &child.write_end, &attributes, 0) != FALSE, "the holding pipe is created");
    HANDLE null_sink = CreateFileW(L"NUL", GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, &attributes,
                                   OPEN_EXISTING, 0, nullptr);
    if (null_sink == INVALID_HANDLE_VALUE) {
        CloseHandle(read_end);
        CloseHandle(child.write_end);
        child.write_end = nullptr;
        throw std::runtime_error("the null sink is available");
    }
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    startup.dwFlags = STARTF_USESTDHANDLES;
    startup.hStdInput = read_end;
    startup.hStdOutput = null_sink;
    startup.hStdError = null_sink;
    std::wstring command = L"\"" + executable.wstring() + L"\"";
    std::vector<wchar_t> line(command.begin(), command.end());
    line.push_back(L'\0');
    PROCESS_INFORMATION info{};
    const BOOL created = CreateProcessW(executable.c_str(), line.data(), nullptr, nullptr, TRUE, CREATE_NO_WINDOW,
                                        nullptr, working_directory.c_str(), &startup, &info);
    const DWORD failure = created ? ERROR_SUCCESS : GetLastError();
    CloseHandle(read_end);
    CloseHandle(null_sink);
    require(created != FALSE, "the synthetic client starts (error " + std::to_string(failure) + ")");
    CloseHandle(info.hThread);
    child.process = info.hProcess;
}

bool wait_for_client(const fs::path& root) {
    const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(20);
    while (std::chrono::steady_clock::now() < deadline) {
        if (!si::running_steam(root).empty()) return true;
        std::this_thread::sleep_for(std::chrono::milliseconds(100));
    }
    return false;
}

bool wait_for_client_exit(const fs::path& root) {
    const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(5);
    while (std::chrono::steady_clock::now() < deadline) {
        if (si::running_steam(root).empty()) return true;
        std::this_thread::sleep_for(std::chrono::milliseconds(100));
    }
    return false;
}

// The recovery journal is trusted only for the exact state file and Steam client
// it was written for. Anything else is refused and left for review so a
// misdirected journal can never rewrite unrelated Steam files.
void test_scoped_recovery() {
    const fs::path root = fs::current_path() / L"steam-scoped-recovery";
    fs::remove_all(root);
    const fs::path client = root / L"client";
    const fs::path catalogue = client / L"userdata" / L"555" / L"config" / L"shortcuts.vdf";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path journal = si::to_wide(si::journal_path(state_file));
    fs::create_directories(catalogue.parent_path());

    const std::vector<uint8_t> original =
        sv::serialize({si::make_entry("0", client / L"game.exe", client, "Other", "", "", 5)});
    si::write_bytes(catalogue, original);
    const std::string hash = si::sha256_bytes(original);

    const auto document_for = [&](const fs::path& target_catalogue, const fs::path& target_state,
                                  const fs::path& backup) {
        si::Json document = si::Json::object();
        document.set("schema", si::Json::integer(1));
        document.set("operation", si::Json::string("register"));
        document.set("state", si::Json::string(si::to_utf8(target_state.native())));
        document.set("statePrevious", si::Json::string(""));
        document.set("catalogue", si::Json::string(si::to_utf8(target_catalogue.native())));
        document.set("previous", si::Json::string(hash));
        document.set("target", si::Json::string("never-applied"));
        document.set("backup", si::Json::string(backup.empty() ? "" : si::to_utf8(backup.native())));
        document.set("artwork", si::Json::array());
        return document;
    };
    const auto write_journal = [&](const si::Json& document) {
        const std::string text = si::dump_json(document, 2);
        si::write_bytes(journal, std::vector<uint8_t>(text.begin(), text.end()));
    };

    // The correctly scoped journal is trusted: nothing was applied, so the
    // journal is cleared and the catalogue is left exactly as it was.
    write_journal(document_for(catalogue, state_file, {}));
    si::Outcome accepted = si::recover_scoped(journal, state_file, {client});
    require(accepted.ok, "a correctly scoped journal is reconciled: " + accepted.message);
    require(!accepted.changed, "an unapplied write does not report a change");
    require(!fs::exists(journal), "the accepted journal is cleared");
    require(si::read_bytes(catalogue) == original, "the accepted recovery leaves the catalogue untouched");

    // A journal written for another WorldOverhaul state file is refused.
    write_journal(document_for(catalogue, root / L"state" / L"other.json", {}));
    si::Outcome wrong_state = si::recover_scoped(journal, state_file, {client});
    require(!wrong_state.ok, "a journal naming another state file is refused: " + wrong_state.message);
    require(fs::exists(journal), "the refused state journal is kept for review");

    // A catalogue outside the selected Steam client is refused and never touched.
    const fs::path foreign = root / L"elsewhere" / L"config" / L"shortcuts.vdf";
    fs::create_directories(foreign.parent_path());
    si::write_bytes(foreign, original);
    write_journal(document_for(foreign, state_file, {}));
    si::Outcome outside = si::recover_scoped(journal, state_file, {client});
    require(!outside.ok, "a catalogue outside the selected client is refused: " + outside.message);
    require(fs::exists(journal) && si::read_bytes(foreign) == original, "the foreign catalogue is never touched");

    // A catalogue inside the client that is not the userdata config catalogue.
    const fs::path wrong_parent = client / L"userdata" / L"555" / L"data" / L"shortcuts.vdf";
    fs::create_directories(wrong_parent.parent_path());
    si::write_bytes(wrong_parent, original);
    write_journal(document_for(wrong_parent, state_file, {}));
    require(!si::recover_scoped(journal, state_file, {client}).ok, "a catalogue outside a config folder is refused");

    const fs::path wrong_name = client / L"userdata" / L"555" / L"config" / L"shortcuts2.vdf";
    si::write_bytes(wrong_name, original);
    write_journal(document_for(wrong_name, state_file, {}));
    require(!si::recover_scoped(journal, state_file, {client}).ok, "a catalogue that is not shortcuts.vdf is refused");

    // Artwork outside the client is refused even when the catalogue is scoped.
    {
        si::Json document = document_for(catalogue, state_file, {});
        si::Json artwork = si::Json::array();
        si::Json item = si::Json::object();
        item.set("path", si::Json::string(si::to_utf8(foreign.native())));
        item.set("previous", si::Json::string(hash));
        item.set("target", si::Json::string("never-applied"));
        item.set("backup", si::Json::string(""));
        artwork.items.push_back(item);
        document.set("artwork", artwork);
        write_journal(document);
    }
    require(!si::recover_scoped(journal, state_file, {client}).ok, "artwork outside the selected client is refused");
    require(fs::exists(journal), "the artwork journal is kept for review");

    // A recorded backup outside WorldOverhaul's Steam backup folder is refused.
    write_journal(document_for(catalogue, state_file, foreign));
    require(!si::recover_scoped(journal, state_file, {client}).ok,
            "a backup outside the Steam backup folder is refused");
    require(fs::exists(journal), "the backup journal is kept for review");

    fs::remove_all(root);
}

// The restart gate never treats an unknown, missing or unlaunchable client as
// ready, and it never infers sign-in from a running process or from the account
// profile directory an earlier session left behind. No real Steam client is
// started; the player confirms the sign-in in the UI.
void test_restart_gate() {
    const fs::path root = fs::current_path() / L"steam-restart-gate";
    fs::remove_all(root);

    si::LaunchOutcome unknown = si::restart_steam(si::Target{}, 0);
    require(!unknown.ok && !unknown.ready, "an unknown Steam root is never ready: " + unknown.message);

    const fs::path absent_root = root / L"absent";
    fs::create_directories(absent_root / L"userdata" / L"4242" / L"config");
    si::LaunchOutcome absent = si::restart_steam(si::Target{absent_root, "4242"}, 0);
    require(!absent.ok && !absent.ready, "a client without steam.exe is not ready: " + absent.message);
    require(absent.message.find("steam.exe") != std::string::npos, "the message names the missing client executable");

    const fs::path broken_root = root / L"broken";
    fs::create_directories(broken_root / L"userdata" / L"4242" / L"config");
    write_file(broken_root / L"steam.exe", "not a portable executable");
    si::LaunchOutcome broken = si::restart_steam(si::Target{broken_root, "4242"}, 0);
    require(!broken.ok && !broken.ready, "an unlaunchable steam.exe is not ready: " + broken.message);

    // A synthetically running client whose image is really <root>\steam.exe.
    const fs::path running_root = root / L"running";
    fs::create_directories(running_root / L"userdata" / L"4242");
    require(stage_client_image(system_command(), running_root / L"steam.exe"), "the test client image is staged");
    ChildProcess client;
    spawn_synthetic_client(running_root / L"steam.exe", running_root, client);
    require(wait_for_client(running_root), "the restart-gate synthetic client is observable (" + si::to_utf8(running_root.native()) + ")");

    si::LaunchOutcome no_profile = si::restart_steam(si::Target{running_root, "4242"}, 0);
    require(no_profile.ok && !no_profile.ready,
            "a running client without the selected profile is not ready: " + no_profile.message);

    fs::create_directories(running_root / L"userdata" / L"4242" / L"config");
    si::LaunchOutcome running = si::restart_steam(si::Target{running_root, "4242"}, 0);
    require(running.ok && !running.ready,
            "a running client is never claimed as signed in: " + running.message);
    require(running.message.find("sign in") != std::string::npos,
            "the gate tells the player to confirm the sign-in");

    client.stop();
    require(wait_for_client_exit(running_root), "the synthetic client is gone after cleanup");

    fs::remove_all(root);
}

// A shortcut the player created by hand is never adopted, even when it already
// carries our launcher and our own default name, or no name at all. Ownership is
// the recorded id plus the exact launcher, so a fresh entry is allocated beside
// the player's entry instead of taking it over.
void test_no_adoption() {
    const fs::path root = fs::current_path() / L"steam-no-adoption";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    si::Target target{root / L"steam", "7373"};
    const fs::path config = target.userdata() / L"config";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";

    std::vector<sv::Node> manual;
    manual.push_back(si::make_entry("0", install.launcher, install.start_dir, install.name, "", "", 505));
    manual.push_back(si::make_entry("1", install.launcher, install.start_dir, "", "", "", 606));
    si::write_bytes(config / L"shortcuts.vdf", sv::serialize(manual));

    si::Outcome added = si::register_shortcut(target, install, state_file, backup_dir, false);
    require(added.ok, "registration beside unowned launcher entries succeeds: " + added.message);
    const si::Catalogue after = si::load_catalogue(config / L"shortcuts.vdf");
    require(after.entries.size() == 3, "both player entries stay and one owned entry is added");
    const sv::Node* named = entry_for(after.entries, 505);
    const sv::Node* nameless = entry_for(after.entries, 606);
    const std::string* kept = named ? sv::text_of(named->children, "AppName") : nullptr;
    require(kept && *kept == install.name, "the player's default-named entry keeps its name");
    require(nameless != nullptr, "the player's unnamed entry is left alone");
    const si::State state = si::load_state(state_file);
    require(state.entries.size() == 1, "only the newly appended entry is owned");
    require(si::unsigned_id(state.entries[0].id) != si::unsigned_id(505) &&
                si::unsigned_id(state.entries[0].id) != si::unsigned_id(606),
            "the owned entry uses its own id");

    fs::remove_all(root);
}

// StartDir is the player's field too: only a value this installer last wrote is
// replaced, so a start directory the player set survives an update.
void test_start_dir_preserved() {
    const fs::path root = fs::current_path() / L"steam-startdir";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    si::Target target{root / L"steam", "8484"};
    const fs::path config = target.userdata() / L"config";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";

    require(si::register_shortcut(target, install, state_file, backup_dir, false).ok, "the shortcut registers");
    const int32_t id = si::load_state(state_file).entries[0].id;

    si::Catalogue edited = si::load_catalogue(config / L"shortcuts.vdf");
    sv::Node* entry = const_cast<sv::Node*>(entry_for(edited.entries, id));
    require(entry != nullptr, "the owned entry is present");
    sv::write_text(entry->children, "StartDir", "\"D:/Games/Soviet\"");
    si::write_bytes(config / L"shortcuts.vdf", sv::serialize(edited.entries));

    si::Install moved = install;
    moved.start_dir = root / L"elsewhere" / L"WorldOverhaul";
    si::Outcome updated = si::register_shortcut(target, moved, state_file, backup_dir, false);
    require(updated.ok, "the update succeeds: " + updated.message);
    const si::Catalogue reloaded = si::load_catalogue(config / L"shortcuts.vdf");
    const sv::Node* current = entry_for(reloaded.entries, id);
    const std::string* start = current ? sv::text_of(current->children, "StartDir") : nullptr;
    require(start && *start == "\"D:/Games/Soviet\"",
            std::string("the player's StartDir is preserved, saw: ") + (start ? *start : std::string("<missing>")));

    fs::remove_all(root);
}

// Steam serves a grid slot under either the .png or the .jpg spelling. A .jpg
// the player supplied is their own artwork: it stays, and no conflicting PNG is
// created beside it even when an explicit restore was requested.
void test_artwork_jpg_preserved() {
    const fs::path root = fs::current_path() / L"steam-artwork-sibling";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    si::Target target{root / L"steam", "9596"};
    const fs::path grid = target.userdata() / L"config" / L"grid";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";

    require(si::register_shortcut(target, install, state_file, backup_dir, false).ok, "the shortcut registers");
    const int32_t id = si::load_state(state_file).entries[0].id;
    const std::string png_name = si::artwork_destination("cover", si::unsigned_id(id));
    const std::string jpg_name = png_name.substr(0, png_name.size() - 4) + ".jpg";
    const fs::path png = grid / si::to_wide(png_name);
    const fs::path jpg = grid / si::to_wide(jpg_name);
    require(fs::is_regular_file(png), "the owned cover PNG is installed");

    const std::vector<uint8_t> player = {'p', 'l', 'a', 'y', 'e', 'r'};
    fs::remove(png);
    si::write_bytes(jpg, player);

    si::Outcome updated = si::register_shortcut(target, install, state_file, backup_dir, false);
    require(updated.ok, "an update beside the player's .jpg succeeds: " + updated.message);
    require(!fs::exists(png), "no PNG is created over the player's .jpg sibling");
    require(si::read_bytes(jpg) == player, "the player's .jpg sibling is untouched");

    si::Outcome restored = si::register_shortcut(target, install, state_file, backup_dir, true);
    require(restored.ok, "an explicit restore beside the player's .jpg succeeds: " + restored.message);
    require(!fs::exists(png), "an explicit restore still does not shadow the player's .jpg");
    require(si::read_bytes(jpg) == player, "the player's .jpg survives the explicit restore");

    fs::remove_all(root);
}

// The recorded image is recognised under either spelling, so an owned file that
// now sits at the .jpg name is still removed with its shortcut.
void test_artwork_jpg_removed() {
    const fs::path root = fs::current_path() / L"steam-artwork-removal";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    si::Target target{root / L"steam", "9697"};
    const fs::path grid = target.userdata() / L"config" / L"grid";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";

    require(si::register_shortcut(target, install, state_file, backup_dir, false).ok, "the shortcut registers");
    const int32_t id = si::load_state(state_file).entries[0].id;
    const std::string png_name = si::artwork_destination("cover", si::unsigned_id(id));
    const std::string jpg_name = png_name.substr(0, png_name.size() - 4) + ".jpg";
    const fs::path png = grid / si::to_wide(png_name);
    const fs::path jpg = grid / si::to_wide(jpg_name);
    const std::vector<uint8_t> written = si::read_bytes(png);
    fs::remove(png);
    si::write_bytes(jpg, written);

    si::Outcome removed = si::remove_shortcut(target, install.launcher, state_file, backup_dir);
    require(removed.ok && removed.changed, "removal succeeds: " + removed.message);
    require(!fs::exists(jpg), "the owned .jpg sibling is removed with the shortcut");
    require(!fs::exists(png), "no PNG is left behind");

    fs::remove_all(root);
}

// An artwork map read back from the state file is untrusted: a grid name this
// installer cannot own is dropped, so removal never deletes a file it never
// wrote.
void test_untrusted_artwork_keys() {
    const fs::path root = fs::current_path() / L"steam-artwork-untrusted";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    si::Target target{root / L"steam", "9798"};
    const fs::path grid = target.userdata() / L"config" / L"grid";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";

    require(si::register_shortcut(target, install, state_file, backup_dir, false).ok, "the shortcut registers");
    si::State state = si::load_state(state_file);
    require(state.entries.size() == 1, "one entry is owned");
    const fs::path foreign = grid / L"some-other-image.png";
    si::write_bytes(foreign, std::vector<uint8_t>{'f', 'o', 'r', 'e', 'i', 'g', 'n'});
    state.entries[0].artwork["some-other-image.png"] = si::sha256_file(foreign);
    si::save_state(state_file, state);

    si::Outcome removed = si::remove_shortcut(target, install.launcher, state_file, backup_dir);
    require(removed.ok, "removal succeeds: " + removed.message);
    require(fs::exists(foreign), "an artwork name this installer never wrote is left in place");

    fs::remove_all(root);
}

// The pending journal may only widen the removal set to the client root its own
// userdata/config catalogue names.
void test_journal_target_root() {
    const fs::path root = fs::current_path() / L"steam-journal-root";
    fs::remove_all(root);
    const fs::path journal = root / L"state" / L"steam-integration.json.journal";
    const fs::path client = root / L"client";
    const auto write_journal = [&](const std::string& catalogue) {
        si::Json document = si::Json::object();
        document.set("catalogue", si::Json::string(catalogue));
        const std::string text = si::dump_json(document, 2);
        si::write_bytes(journal, std::vector<uint8_t>(text.begin(), text.end()));
    };

    require(si::journal_target_root(journal).empty(), "an absent journal names no client");

    write_journal(si::to_utf8(client / L"userdata" / L"4242" / L"config" / L"shortcuts.vdf"));
    require(si::canonical_path(si::journal_target_root(journal)) == si::canonical_path(client),
            "a legible journal names its own Steam client root");

    write_journal(si::to_utf8(root / L"elsewhere" / L"shortcuts.vdf"));
    require(si::journal_target_root(journal).empty(), "a catalogue outside userdata/config is refused");
    write_journal(si::to_utf8(client / L"userdata" / L"4242" / L"config" / L"other.vdf"));
    require(si::journal_target_root(journal).empty(), "a catalogue that is not shortcuts.vdf is refused");

    si::write_bytes(journal, std::vector<uint8_t>{'n', 'o', 't', ' ', 'j', 's', 'o', 'n'});
    require(si::journal_target_root(journal).empty(), "an unreadable journal is refused");

    fs::remove_all(root);
}

// An existing path where a grid image belongs that is not a regular file must
// fail the whole write instead of being treated as absent and overwritten.
void test_grid_path_fail_closed() {
    const fs::path root = fs::current_path() / L"steam-grid-fail";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    si::Target target{root / L"steam", "9899"};
    const fs::path config = target.userdata() / L"config";
    const fs::path grid = config / L"grid";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";

    require(si::register_shortcut(target, install, state_file, backup_dir, false).ok, "the shortcut registers");
    const int32_t id = si::load_state(state_file).entries[0].id;
    const fs::path cover = grid / si::to_wide(si::artwork_destination("cover", si::unsigned_id(id)));
    require(fs::is_regular_file(cover), "the owned cover PNG is installed");
    const std::string catalogue_before = si::load_catalogue(config / L"shortcuts.vdf").hash;
    fs::remove(cover);
    fs::create_directories(cover);

    si::Outcome refused = si::register_shortcut(target, install, state_file, backup_dir, true);
    require(!refused.ok, "a directory in place of a grid image fails closed: " + refused.message);
    require(refused.message.find("nothing was changed") != std::string::npos,
            "the failure is reported before anything is written: " + refused.message);
    require(fs::is_directory(cover), "the unexpected path is left untouched");
    require(si::load_catalogue(config / L"shortcuts.vdf").hash == catalogue_before,
            "the catalogue is not rewritten when the artwork plan fails");

    fs::remove_all(root);
}

// An existing state path that is not a regular file is an error, not an empty
// record: returning an empty state would let the write overwrite whatever is
// really there.
void test_state_path_fail_closed() {
    const fs::path root = fs::current_path() / L"steam-state-fail";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    si::Target target{root / L"steam", "9900"};
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"backups";
    fs::create_directories(state_file);

    si::Outcome refused = si::register_shortcut(target, install, state_file, backup_dir, false);
    require(!refused.ok, "an unusable state path fails closed: " + refused.message);
    require(refused.message.find("state") != std::string::npos,
            "the failure names the state: " + refused.message);
    require(!fs::exists(target.userdata() / L"config" / L"shortcuts.vdf"),
            "no catalogue is written when the state cannot be read");

    fs::remove_all(root);
}

// Recovery reconciles the journal's file set with the ownership record it
// started from, and it acts only on a journal it fully understands. These
// fixtures drive the finished/untouched/partial decisions with a matching and a
// foreign state, refuse unrelated catalogue layouts and unsupported journals,
// and confirm that a client running again blocks a repair. No real Steam client
// is started here; the combined restart/steam-timeout coverage lives in
// test_restart_timeout below.
void test_recovery_consistency() {
    const fs::path root = fs::current_path() / L"steam-recovery-consistency";
    fs::remove_all(root);
    const si::Install install = make_install(root);
    const fs::path client = root / L"client";
    const fs::path config = client / L"userdata" / L"7070" / L"config";
    const fs::path grid = config / L"grid";
    const fs::path catalogue = config / L"shortcuts.vdf";
    const fs::path state_file = root / L"state" / L"steam-integration.json";
    const fs::path backup_dir = root / L"state" / L"steam-backups";
    const fs::path journal = si::to_wide(si::journal_path(state_file));
    fs::create_directories(grid);
    std::error_code ignored;

    const int32_t id = 4242;
    const std::string cover_name = si::artwork_destination("cover", si::unsigned_id(id));
    const fs::path cover = grid / si::to_wide(cover_name);

    std::vector<sv::Node> before;
    before.push_back(si::make_entry("0", client / L"other.exe", client, "Other", "", "", 9));
    const std::vector<uint8_t> before_bytes = sv::serialize(before);
    const std::string before_hash = si::sha256_bytes(before_bytes);
    std::vector<sv::Node> after = before;
    after.push_back(si::make_entry("1", install.launcher, install.start_dir, "WorldOverhaul", "", "", id));
    const std::vector<uint8_t> after_bytes = sv::serialize(after);
    const std::string after_hash = si::sha256_bytes(after_bytes);
    const std::vector<uint8_t> cover_before = {'o', 'l', 'd'};
    const std::vector<uint8_t> cover_after = {'n', 'e', 'w'};
    const std::string cover_before_hash = si::sha256_bytes(cover_before);
    const std::string cover_after_hash = si::sha256_bytes(cover_after);

    // Backups recovery is allowed to read live under WorldOverhaul's own folder.
    fs::create_directories(backup_dir);
    const fs::path catalogue_backup = backup_dir / L"shortcuts.vdf.recovery.bak";
    const fs::path cover_backup = backup_dir / L"4242p.png.recovery.bak";
    si::write_bytes(catalogue_backup, before_bytes);
    si::write_bytes(cover_backup, cover_before);

    si::Json entry = si::Json::object();
    entry.set("root", si::Json::string(si::canonical_path(client)));
    entry.set("account", si::Json::string("7070"));
    entry.set("launcher", si::Json::string(si::canonical_path(install.launcher)));
    entry.set("name", si::Json::string("WorldOverhaul"));
    entry.set("id", si::Json::integer(id));
    entry.set("catalogue", si::Json::string(after_hash));
    si::Json owned_art = si::Json::object();
    owned_art.set(cover_name, si::Json::string(cover_after_hash));
    entry.set("artwork", owned_art);
    entry.set("fields", si::Json::object());

    const auto journal_with = [&](const std::string& state_previous) {
        si::Json document = si::Json::object();
        document.set("schema", si::Json::integer(1));
        document.set("operation", si::Json::string("register"));
        document.set("state", si::Json::string(si::to_utf8(state_file.native())));
        document.set("statePrevious", si::Json::string(state_previous));
        document.set("catalogue", si::Json::string(si::to_utf8(catalogue.native())));
        document.set("previous", si::Json::string(before_hash));
        document.set("target", si::Json::string(after_hash));
        document.set("backup", si::Json::string(si::to_utf8(catalogue_backup.native())));
        document.set("entry", entry);
        si::Json artwork = si::Json::array();
        si::Json item = si::Json::object();
        item.set("path", si::Json::string(si::to_utf8(cover.native())));
        item.set("previous", si::Json::string(cover_before_hash));
        item.set("target", si::Json::string(cover_after_hash));
        item.set("backup", si::Json::string(si::to_utf8(cover_backup.native())));
        artwork.items.push_back(item);
        document.set("artwork", artwork);
        return document;
    };
    const auto write_journal = [&](const si::Json& document) {
        const std::string text = si::dump_json(document, 2);
        si::write_bytes(journal, std::vector<uint8_t>(text.begin(), text.end()));
    };
    const auto write_applied = [&]() {
        si::write_bytes(catalogue, after_bytes);
        si::write_bytes(cover, cover_after);
    };

    // The exact ownership record this transaction produces.
    si::State planned;
    {
        si::StateEntry record;
        record.root = si::canonical_path(client);
        record.account = "7070";
        record.launcher = si::canonical_path(install.launcher);
        record.name = "WorldOverhaul";
        record.id = id;
        record.catalogue = after_hash;
        record.artwork[cover_name] = cover_after_hash;
        planned.entries.push_back(record);
    }

    // (1) Idempotent completion: the files and the ownership record are already
    // final, so the journal is only cleared and nothing is rewritten.
    write_applied();
    si::save_state(state_file, planned);
    const std::string planned_hash = si::sha256_file(state_file);
    write_journal(journal_with(""));
    si::Outcome idempotent = si::recover_scoped(journal, state_file, {client});
    require(idempotent.ok && idempotent.changed, "an already-finished write is completed: " + idempotent.message);
    require(!fs::exists(journal), "the finished journal is cleared");
    require(si::sha256_file(state_file) == planned_hash, "the finished ownership record is left exactly as it was");
    require(si::sha256_file(catalogue) == after_hash && si::sha256_file(cover) == cover_after_hash,
            "the finished files are left exactly as they were");

    // (2) Finished files with the ownership record still at the pre-write value:
    // recovery records the entry it planned, then verifies and clears the journal.
    fs::remove(state_file, ignored);
    write_applied();
    write_journal(journal_with(""));
    si::Outcome finished = si::recover_scoped(journal, state_file, {client});
    require(finished.ok && finished.changed, "a write that only needs its record is finished: " + finished.message);
    require(!fs::exists(journal), "the completed journal is cleared");
    require(si::sha256_file(state_file) == planned_hash, "the recorded ownership matches what the write meant to save");
    require(si::load_state(state_file).entries.size() == 1, "the finished write owns exactly one shortcut");

    // (3) Finished files whose ownership record someone else changed is left for
    // review: neither the foreign state nor the files are touched.
    si::State foreign;
    {
        si::StateEntry other;
        other.root = si::canonical_path(client);
        other.account = "7070";
        other.launcher = si::canonical_path(install.launcher);
        other.name = "NotWorldOverhaul";
        other.id = 9999;
        foreign.entries.push_back(other);
    }
    si::save_state(state_file, foreign);
    const std::string foreign_hash = si::sha256_file(state_file);
    write_applied();
    write_journal(journal_with(""));
    si::Outcome foreign_state = si::recover_scoped(journal, state_file, {client});
    require(!foreign_state.ok, "a foreign ownership record stops recovery: " + foreign_state.message);
    require(fs::exists(journal), "the journal is kept when the ownership record is foreign");
    require(si::sha256_file(state_file) == foreign_hash, "the foreign ownership record is never overwritten");
    require(si::sha256_file(catalogue) == after_hash, "the applied catalogue is left as it was");

    // (4) Unrelated catalogue layouts under the same client are refused: only
    // <root>/userdata/<account>/config/shortcuts.vdf is a catalogue we may act on.
    std::vector<fs::path> unrelated;
    unrelated.push_back(client / L"config" / L"shortcuts.vdf");
    unrelated.push_back(client / L"userdata" / L"userdata" / L"config" / L"shortcuts.vdf");
    for (const fs::path& wrong : unrelated) {
        fs::create_directories(wrong.parent_path());
        si::write_bytes(wrong, after_bytes);
        si::Json document = si::Json::object();
        document.set("schema", si::Json::integer(1));
        document.set("operation", si::Json::string("register"));
        document.set("state", si::Json::string(si::to_utf8(state_file.native())));
        document.set("statePrevious", si::Json::string(""));
        document.set("catalogue", si::Json::string(si::to_utf8(wrong.native())));
        document.set("previous", si::Json::string(before_hash));
        document.set("target", si::Json::string(after_hash));
        document.set("backup", si::Json::string(""));
        document.set("artwork", si::Json::array());
        write_journal(document);
        require(!si::recover_scoped(journal, state_file, {client}).ok,
                "a catalogue outside userdata/<account>/config is refused: " + si::to_utf8(wrong.native()));
        require(fs::exists(journal), "the unrelated journal is kept for review");
        require(si::sha256_file(wrong) == after_hash, "an unrelated catalogue is never rewritten");
    }

    // (5) A journal that is absent, unreadable, unsupported or names an unknown
    // operation is never mistaken for "nothing to do".
    const fs::path odd_journal = root / L"state" / L"odd.json.journal";
    require(si::recover_scoped(odd_journal, state_file, {client}).ok, "an absent journal is a no-op");
    fs::create_directories(odd_journal);
    const si::Outcome not_a_file = si::recover_scoped(odd_journal, state_file, {client});
    require(!not_a_file.ok, "a journal path that is not a file is refused: " + not_a_file.message);
    require(fs::is_directory(odd_journal), "the non-file journal path is left exactly as it was");
    fs::remove_all(odd_journal);
    const auto refused_document = [&](si::Json document, const char* why) {
        write_journal(document);
        require(!si::recover_scoped(journal, state_file, {client}).ok, why);
        require(fs::exists(journal), "an unsupported journal is kept for review");
    };
    si::Json unsupported = journal_with("");
    unsupported.set("schema", si::Json::integer(2));
    refused_document(unsupported, "an unsupported journal schema is refused");
    si::Json unknown = journal_with("");
    unknown.set("operation", si::Json::string("frobnicate"));
    refused_document(unknown, "an unknown journal operation is refused");

    // (6) A client that is running again blocks a partial repair; once it is
    // closed the same journal is reconciled normally. The synthetic client is a
    // held-open command interpreter whose image really is <client>\\steam.exe.
    fs::remove(state_file, ignored);
    si::write_bytes(catalogue, after_bytes);   // applied half
    si::write_bytes(cover, cover_before);      // untouched half
    write_journal(journal_with(""));
    require(stage_client_image(system_command(), client / L"steam.exe"), "the test client image is staged");
    {
        ChildProcess running_client;
        spawn_synthetic_client(client / L"steam.exe", client, running_client);
        require(wait_for_client(client), "the recovery synthetic client is observable (" + si::to_utf8(client.native()) + ")");
        si::Outcome blocked = si::recover_scoped(journal, state_file, {client});
        require(!blocked.ok, "a running client stops a partial repair: " + blocked.message);
        require(blocked.message.find("Steam is running") != std::string::npos,
                "the refusal tells the player to close Steam: " + blocked.message);
        require(fs::exists(journal), "the journal is kept while the client is running");
        require(si::sha256_file(catalogue) == after_hash, "no file is rewritten while the client is running");
        running_client.stop();
    }
    require(wait_for_client_exit(client), "the synthetic client is gone after cleanup");
    si::Outcome repaired = si::recover_scoped(journal, state_file, {client});
    require(repaired.ok && repaired.changed, "the partial write is repaired once Steam is closed: " + repaired.message);
    require(!fs::exists(journal), "the repaired journal is cleared");
    require(si::sha256_file(catalogue) == before_hash, "the applied catalogue is rolled back from its backup");
    require(si::sha256_file(cover) == cover_before_hash, "the untouched artwork is left as it was");

    fs::remove_all(root);
}

// The restart gate waits only for the client process to come back. A client that
// was launched but did not stay running must never be reported as ok, so the
// launcher can never start on top of a Steam process that already exited. The
// fixture launches a real, argument-free system image that exits immediately, so
// the bounded wait is exercised without any Steam code.
void test_restart_timeout() {
    const fs::path root = fs::current_path() / L"steam-restart-timeout";
    fs::remove_all(root);
    const fs::path client = root / L"client";
    fs::create_directories(client / L"userdata" / L"4242" / L"config");
    wchar_t system[MAX_PATH] = {0};
    const UINT length = GetSystemDirectoryW(system, MAX_PATH);
    require(length > 0 && length < MAX_PATH, "the system directory is available");
    const fs::path one_shot = fs::path(std::wstring(system, length)) / L"hostname.exe";
    require(fs::is_regular_file(one_shot), "hostname.exe is available for the launch fixture");
    require(stage_client_image(one_shot, client / L"steam.exe"), "the one-shot client image is staged");
    require(si::running_steam(client).empty(), "the one-shot client is not running before the gate is called");
    bool observed = false;
    for (int attempt = 0; attempt < 40 && !observed; ++attempt) {
        si::LaunchOutcome outcome = si::restart_steam(si::Target{client, "4242"}, 0);
        if (!si::running_steam(client).empty()) continue;  // this attempt caught it alive
        require(!outcome.ok, "a client that did not stay running is never reported ready: " + outcome.message);
        require(outcome.message.find("not running") != std::string::npos,
                "the failure tells the player Steam is not running: " + outcome.message);
        observed = true;
    }
    require(observed, "the restart gate observed a launched client that did not stay running");
    fs::remove_all(root);
}

int wmain(int argc, wchar_t** argv) {
    try {
        require(argc == 2, "Supply an existing test-output parent directory");
        const fs::path parent = fs::absolute(argv[1]).lexically_normal();
        require(fs::is_directory(parent), "Test-output parent is missing");
        const fs::path sandbox = parent / (L"steam-integration-" + std::to_wstring(GetCurrentProcessId()));
        fs::create_directories(sandbox);
        // The process seams below match a child's reported image path against the
        // fixture root, so the sandbox must not sit behind a redirecting location
        // (a packaged app's %LOCALAPPDATA%, for example) and must stay short
        // enough for the deeper fixtures: C:\\wo-test is a good parent.
        const fs::path resolved = physical_path(sandbox);
        require(resolved.empty() || si::canonical_path(resolved) == si::canonical_path(sandbox),
                "Supply a test-output parent that Windows does not redirect, for example C:\\wo-test"
                " (the sandbox resolves to a different physical location: " + si::to_utf8(resolved.native()) + ")");
        fs::current_path(sandbox);
        test_binary_vdf();
        test_ids_and_artwork();
        test_registration_transactions();
        test_ownership_guards();
        test_user_edits_preserved();
        test_removal_identity();
        test_recovery_reconciliation();
        test_process_guards();
        test_malformed_and_recovery();
        test_discovery();
        test_scoped_recovery();
        test_restart_gate();
        test_no_adoption();
        test_start_dir_preserved();
        test_artwork_jpg_preserved();
        test_artwork_jpg_removed();
        test_untrusted_artwork_keys();
        test_journal_target_root();
        test_grid_path_fail_closed();
        test_state_path_fail_closed();
        test_recovery_consistency();
        test_restart_timeout();
        fs::current_path(parent);
        fs::remove_all(sandbox);
        std::cout << "PASS: binary VDF round trip, ids/artwork, registration transactions, "
                     "malformed input, scoped recovery, recovery consistency, a bounded restart gate, "
                     "ownership-preserving updates and Steam discovery." << std::endl;
        return 0;
    } catch (const std::exception& error) {
        std::cerr << "FAIL: " << error.what() << std::endl;
        return 1;
    }
}