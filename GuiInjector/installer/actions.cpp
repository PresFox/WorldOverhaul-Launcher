#include <windows.h>
#include <msi.h>
#include <msiquery.h>
#include <commdlg.h>
#include <tlhelp32.h>
#include <shellapi.h>
#include <shlobj.h>
#include <sddl.h>
#include "steam_integration.hpp"
#include <filesystem>
#include <string>
#include <vector>
#include <stdexcept>
#ifdef WO_CLEAN_RELEASE
#include "clean_release.hpp"
#endif

namespace fs = std::filesystem;
namespace {
std::wstring property(MSIHANDLE h, const wchar_t* name) {
    DWORD size = 0; wchar_t empty = 0;
    MsiGetPropertyW(h, name, &empty, &size);
    std::vector<wchar_t> buffer(size + 1);
    ++size;
    if (MsiGetPropertyW(h, name, buffer.data(), &size) != ERROR_SUCCESS) return {};
    return buffer.data();
}
void set(MSIHANDLE h, const wchar_t* name, const std::wstring& value) {
    if (MsiSetPropertyW(h, name, value.c_str()) != ERROR_SUCCESS) throw std::runtime_error("MSI property failure");
}
bool equal(const fs::path& a, const fs::path& b) {
    return _wcsicmp(a.lexically_normal().c_str(), b.lexically_normal().c_str()) == 0;
}
void reject_links(const fs::path& path) {
    for (fs::path part = path; !part.empty(); part = part.parent_path()) {
        DWORD attributes = GetFileAttributesW(part.c_str());
        if (attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_REPARSE_POINT))
            throw std::runtime_error("Installation paths must not pass through junctions or symbolic links.");
        if (part == part.parent_path()) break;
    }
}
fs::path full(const std::wstring& value) {
    fs::path p(value);
    if (!p.is_absolute() || value.find(L'[') != std::wstring::npos || value.find(L']') != std::wstring::npos)
        throw std::runtime_error("Select an absolute game executable path without MSI formatting brackets.");
    return p.lexically_normal();
}
// --- Steam library integration ---------------------------------------------
// The Steam shortcut is an optional convenience: every failure below leaves the
// completed installation untouched and only reports why the shortcut was not
// added. Steam's own files are never written while its client is running.
std::wstring wide_reason(const std::exception& failure) { return steam_integration::to_wide(failure.what()); }
void soft_set(MSIHANDLE h, const wchar_t* name, const std::wstring& value) { MsiSetPropertyW(h, name, value.c_str()); }
bool flag(MSIHANDLE h, const wchar_t* name) { std::wstring value = property(h, name); return !value.empty() && value != L"0"; }
bool is_one(MSIHANDLE h, const wchar_t* name) { return property(h, name) == L"1"; }
std::wstring wide_text(const std::string& value) { return steam_integration::to_wide(value); }
std::vector<fs::path> dedupe_paths(std::vector<fs::path> paths) {
    std::vector<fs::path> result;
    for (const fs::path& path : paths) {
        const std::string key = steam_integration::canonical_path(path);
        if (key.empty()) continue;
        bool seen = false;
        for (const fs::path& existing : result)
            if (steam_integration::canonical_path(existing) == key) { seen = true; break; }
        if (!seen) result.push_back(path.lexically_normal());
    }
    return result;
}
// The launcher paths this MSI positively owns. Uninstall cleanup must never
// touch another WorldOverhaul installation that shares the same Steam account.
std::vector<fs::path> owned_launchers(MSIHANDLE h) {
    std::vector<fs::path> candidates;
    std::wstring install = property(h, L"INSTALLFOLDER");
    if (!install.empty()) candidates.push_back(fs::path(install) / L"worldOverhaul.exe");
    for (const wchar_t* name : {L"GAMEEXE", L"REGISTEREDGAME"}) {
        std::wstring value = property(h, name);
        if (value.empty()) continue;
        try { candidates.push_back(full(value).parent_path() / L"WorldOverhaul" / L"worldOverhaul.exe"); } catch (...) {}
    }
    return dedupe_paths(std::move(candidates));
}
bool launcher_matches(const std::string& recorded, const std::vector<fs::path>& launchers) {
    const std::string key = steam_integration::canonical_path(fs::path(recorded));
    if (key.empty()) return false;
    for (const fs::path& launcher : launchers)
        if (steam_integration::canonical_path(launcher) == key) return true;
    return false;
}
// Only the Steam clients this installation positively owns: an entry whose
// recorded launcher is this MSI's own launcher. Another WorldOverhaul install
// recorded in the same shared state - or any client merely present on the
// machine - is never a candidate for closing or for recovery.
std::vector<fs::path> owned_state_roots(const steam_integration::State& state,
                                        const std::vector<fs::path>& launchers) {
    std::vector<fs::path> roots;
    for (const steam_integration::StateEntry& entry : state.entries) {
        if (entry.root.empty()) continue;
        if (!launcher_matches(entry.launcher, launchers)) continue;
        roots.push_back(fs::path(entry.root));
    }
    return dedupe_paths(std::move(roots));
}
void clear_steam_session(MSIHANDLE h) {
    for (const wchar_t* name : {L"STEAMNEEDSRESTART", L"STEAMREADY", L"STEAMCLOSEDBYINSTALLER",
                                L"STEAMREGISTERED", L"STEAMLAUNCHALLOWED", L"STEAMMESSAGE"})
        soft_set(h, name, L"");
    soft_set(h, L"STEAMRUNNING", L"0");
}
void report(MSIHANDLE h, const std::wstring& text, bool warning) {
    MSIHANDLE record = MsiCreateRecord(1);
    MsiRecordSetStringW(record, 0, text.c_str());
    MsiProcessMessage(h, warning ? INSTALLMESSAGE_WARNING : INSTALLMESSAGE_INFO, record);
    MsiCloseHandle(record);
}
void report_if_needed(MSIHANDLE h, const std::wstring& message, bool warning) {
    if (!message.empty()) report(h, message, warning);
}
std::wstring token_user_sid() {
    HANDLE token = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return {};
    DWORD size = 0;
    std::wstring sid;
    // The sizing probe normally fails with ERROR_INSUFFICIENT_BUFFER and reports
    // the required length; that is the success path here. A different failure, or
    // an empty length, is refused instead of being mistaken for an unusable token.
    if (!GetTokenInformation(token, TokenUser, nullptr, 0, &size) &&
        GetLastError() != ERROR_INSUFFICIENT_BUFFER) { CloseHandle(token); return {}; }
    if (!size) { CloseHandle(token); return {}; }
    std::vector<unsigned char> buffer(size);
    if (GetTokenInformation(token, TokenUser, buffer.data(), size, &size)) {
        auto* user = reinterpret_cast<TOKEN_USER*>(buffer.data());
        LPWSTR text = nullptr;
        if (ConvertSidToStringSidW(user->User.Sid, &text)) { sid.assign(text); LocalFree(text); }
    }
    CloseHandle(token);
    return sid;
}

bool elevated_process() {
    HANDLE token = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return true;
    TOKEN_ELEVATION elevation{}; DWORD size = 0;
    BOOL queried = GetTokenInformation(token, TokenElevation, &elevation, sizeof(elevation), &size);
    CloseHandle(token);
    return !queried || elevation.TokenIsElevated;
}
// Only the interactive user who owns the Steam client may have a shortcut added.
// Elevated sessions, SYSTEM and the service accounts are refused rather than
// guessed, because their profile is not the one that runs Steam.
bool steam_user_allowed(std::wstring& reason) {
    std::wstring sid = token_user_sid();
    if (sid.empty()) { reason = L"Windows could not identify the interactive user, so the Steam shortcut was not added."; return false; }
    if (sid == L"S-1-5-18") { reason = L"Setup is running as SYSTEM, so the Steam shortcut was not added."; return false; }
    if (sid.rfind(L"S-1-5-19", 0) == 0 || sid.rfind(L"S-1-5-20", 0) == 0) {
        reason = L"Setup is running as a Windows service account, so the Steam shortcut was not added."; return false;
    }
    if (elevated_process()) {
        reason = L"Setup was started as administrator. The installation is complete; run setup normally to add the Steam shortcut.";
        return false;
    }
    return true;
}
fs::path local_appdata() {
    wchar_t value[32768]{}; DWORD size = GetEnvironmentVariableW(L"LOCALAPPDATA", value, 32768);
    if (size > 0 && size < 32768) return fs::path(value);
    wchar_t folder[MAX_PATH]{};
    if (SHGetFolderPathW(nullptr, CSIDL_LOCAL_APPDATA, nullptr, 0, folder) == S_OK) return fs::path(folder);
    return {};
}
// Durable identity lives per user, outside the WorldOverhaul runtime tree, so a
// clean release never destroys the record of what the installer wrote to Steam.
fs::path steam_state_file() {
    fs::path base = local_appdata();
    return base.empty() ? fs::path() : base / L"WorldOverhaul" / L"steam-integration.json";
}
fs::path steam_backup_dir() {
    fs::path base = local_appdata();
    return base.empty() ? fs::path() : base / L"WorldOverhaul" / L"steam-backups";
}
std::vector<steam_integration::Target> steam_targets() {
    return steam_integration::registration_targets(steam_integration::steam_roots());
}
// Resolve the Steam client/account this shortcut belongs to. The setup page
// preselects the only detected target and otherwise requires a guided choice.
bool select_target(MSIHANDLE h, steam_integration::Target& target, std::wstring& reason) {
    std::vector<steam_integration::Target> targets = steam_targets();
    std::wstring root = property(h, L"STEAMROOT");
    std::wstring account = property(h, L"STEAMACCOUNT");
    if (!root.empty()) {
        for (const auto& candidate : targets)
            if (equal(candidate.root, fs::path(root)) && candidate.account == steam_integration::to_utf8(account)) { target = candidate; return true; }
        target = steam_integration::Target{fs::path(root), steam_integration::to_utf8(account)};
        if (target.account.empty()) { reason = L"Choose the Steam account that should own the shortcut; nothing was changed yet."; return false; }
        return true;
    }
    if (targets.size() == 1) {
        target = targets[0];
        if (target.account.empty()) {
            reason = L"Steam has not created an account profile yet. Sign in to Steam once, then run setup again to add the shortcut.";
            return false;
        }
        return true;
    }
    reason = targets.empty() ? L"No Steam client was detected, so no Steam shortcut was added."
                             : L"Choose the Steam account for the shortcut on the setup page; nothing was changed yet.";
    return false;
}

void initialize(MSIHANDLE h) {
#ifdef WO_CLEAN_RELEASE
    // Costing must schedule even matching versions and edited unversioned files:
    // they will all be absent after the clean action. No REINSTALL=ALL on fresh installs.
    if (property(h,L"Installed").empty() && _wcsicmp(property(h,L"REMOVE").c_str(),L"ALL"))
        set(h,L"REINSTALLMODE",L"amus");
#endif
    // Set only by a completed file picker in this UI session. Clearing it here keeps
    // a stale value from navigating the setup wizard on its own.
    set(h,L"BROWSESELECTED",L"");
    // Recomputed by DetectSteam. A lone detected installation, or the game this
    // package is already registered to, is reviewed on the setup page directly.
    set(h,L"STEAMDIRECTREVIEW",L"");
    clear_steam_session(h);
    // A previous uninstall may have left an owned Steam entry because Steam was
    // running. Offer a reachable retry from the selection page instead of
    // silently forgetting the durable state.
    try {
        fs::path state = steam_state_file();
        steam_integration::State owned = state.empty() ? steam_integration::State{} : steam_integration::load_state(state);
        set(h, L"STEAMCLEANUPNEEDED", owned.entries.empty() ? L"" : L"1");
    } catch (...) {
        soft_set(h, L"STEAMCLEANUPNEEDED", L"");
    }
    if (!property(h,L"HELPERGAME").empty()) {
        set(h,L"WIXUI_EXITDIALOGOPTIONALCHECKBOXTEXT",L"");
        set(h,L"WIXUI_EXITDIALOGOPTIONALCHECKBOX",L"");
    }
    if (property(h,L"CHOICESINITIALIZED").empty()) {
        const bool fresh=property(h,L"REGISTEREDGAME").empty();
        if (property(h,L"DESKTOPSHORTCUT").empty() && (fresh || !property(h,L"PREVIOUSDESKTOP").empty())) set(h,L"DESKTOPSHORTCUT",L"1");
        if (property(h,L"MENUSHORTCUT").empty() && (fresh || !property(h,L"PREVIOUSMENU").empty())) set(h,L"MENUSHORTCUT",L"1");
        set(h,L"CHOICESINITIALIZED",L"1");
    }
    if (GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "wine_get_version")) {
        set(h, L"WINEDETECTED", L"1");
        set(h, L"DESKTOPSHORTCUT", L""); set(h, L"MENUSHORTCUT", L"");
    }
    if (property(h,L"GAMEEXE").empty()) set(h,L"GAMEEXE",property(h,L"REGISTEREDGAME"));
    if (!property(h,L"GAMEEXE").empty()) {
        fs::path root = full(property(h,L"GAMEEXE")).parent_path();
        set(h,L"INSTALLFOLDER",(root / L"WorldOverhaul").wstring() + L"\\");
        // Runs in the execute sequence before costing, with the selected game
        // path. Keep the new settings file absent until the launcher imports old
        // preferences; default seeding must not override that migration.
        const auto runtime = root / L"WorldOverhaul";
        const bool legacy = fs::is_regular_file(runtime / L"injector.ini") ||
            fs::is_regular_file(runtime / L"config/gui_injector/injector.ini") ||
            fs::is_regular_file(runtime / L"config/gui_injector/preferences.ini");
        set(h,L"LEGACYLAUNCHERSETTINGS",legacy ? L"1" : L"");
    } else {
        set(h,L"LEGACYLAUNCHERSETTINGS",L"");
    }
}
// A Windows x64 game executable: PE32+ AMD64, without tying installation to one
// game build. Shared by the path check and by read-only detection, so the
// installer never preselects a candidate the next page would reject.
bool x64_game_executable(const fs::path& exe, std::string* reason = nullptr) {
    HANDLE file = CreateFileW(exe.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, 0, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        if (reason) *reason = "Cannot read the selected game executable.";
        return false;
    }
    IMAGE_DOS_HEADER dos{}; IMAGE_NT_HEADERS64 nt{}; DWORD bytes = 0;
    bool valid = ReadFile(file,&dos,sizeof(dos),&bytes,nullptr) && bytes == sizeof(dos) && dos.e_magic == IMAGE_DOS_SIGNATURE && dos.e_lfanew > 0;
    if (valid) {
        SetFilePointer(file,dos.e_lfanew,nullptr,FILE_BEGIN);
        valid = ReadFile(file,&nt,sizeof(nt),&bytes,nullptr) && bytes == sizeof(nt) && nt.Signature == IMAGE_NT_SIGNATURE && nt.FileHeader.Machine == IMAGE_FILE_MACHINE_AMD64 && nt.OptionalHeader.Magic == IMAGE_NT_OPTIONAL_HDR64_MAGIC;
    }
    CloseHandle(file);
    if (!valid && reason) *reason = "The selected file is not a Windows x64 game executable.";
    return valid;
}

void validate(MSIHANDLE h, bool check_locks) {
    fs::path exe = full(property(h, L"GAMEEXE"));
    auto helper = property(h,L"HELPERGAME");
    if (!helper.empty() && !equal(exe,full(helper)))
        throw std::runtime_error("The game path must match the Linux helper's selection.");
    if (_wcsicmp(exe.filename().c_str(), L"soviet64.exe") || !fs::is_regular_file(exe))
        throw std::runtime_error("Please select the existing SOVIET64.exe in your game installation.");
    // Validate a PE32+ AMD64 executable, without tying installation to one game build.
    std::string pe_reason;
    if (!x64_game_executable(exe, &pe_reason)) throw std::runtime_error(pe_reason);
    fs::path destination = exe.parent_path() / L"WorldOverhaul";
    reject_links(destination);
    auto registered = property(h,L"REGISTEREDGAME");
    if (!registered.empty() && !equal(exe,full(registered)))
        throw std::runtime_error("This installer is registered to another game directory. Uninstall it before changing the destination; user data will be preserved.");
    set(h,L"INSTALLFOLDER",destination.wstring() + L"\\");
    if (MsiSetTargetPathW(h,L"INSTALLFOLDER",(destination.wstring()+L"\\").c_str()) != ERROR_SUCCESS)
        throw std::runtime_error("Windows Installer could not resolve the installation directory.");
    if (!check_locks) return;
    HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS,0);
    if (snapshot == INVALID_HANDLE_VALUE) throw std::runtime_error("Cannot check whether the game and launcher are closed.");
    PROCESSENTRY32W entry{}; entry.dwSize=sizeof(entry); bool busy=false, launcher_failed=false;
    if (Process32FirstW(snapshot,&entry)) do {
        const bool launcher = _wcsicmp(entry.szExeFile,L"worldOverhaul.exe") == 0;
        if (!launcher && _wcsicmp(entry.szExeFile,L"soviet64.exe")) continue;
        HANDLE process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION,FALSE,entry.th32ProcessID);
        wchar_t name[32768]; DWORD length=32768;
        if (!process) {
            if (GetLastError() != ERROR_INVALID_PARAMETER) busy=true;
            continue;
        }
        if (!QueryFullProcessImageNameW(process,0,name,&length)) busy=true;
        else if (!launcher && equal(name,exe)) busy=true;
        else if (launcher && equal(name,destination/L"worldOverhaul.exe")) {
            // Reopen with termination rights, then verify the executable again
            // on that same handle before terminating. Never kill by name alone.
            HANDLE target = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_TERMINATE | SYNCHRONIZE,
                                        FALSE,entry.th32ProcessID);
            if (!target) {
                if (GetLastError() != ERROR_INVALID_PARAMETER) launcher_failed=true;
            } else {
                length=32768;
                if (WaitForSingleObject(target,0) != WAIT_OBJECT_0) {
                    if (!QueryFullProcessImageNameW(target,0,name,&length)) launcher_failed=true;
                    else if (equal(name,destination/L"worldOverhaul.exe")) {
                        MSIHANDLE record=MsiCreateRecord(0);
                        MsiRecordSetStringW(record,0,L"Closing the WorldOverhaul launcher in the selected installation before updating files.");
                        MsiProcessMessage(h,INSTALLMESSAGE_INFO,record); MsiCloseHandle(record);
                        if (!TerminateProcess(target,0) && WaitForSingleObject(target,0) != WAIT_OBJECT_0)
                            launcher_failed=true;
                        else if (WaitForSingleObject(target,10000) != WAIT_OBJECT_0)
                            launcher_failed=true;
                    }
                }
                CloseHandle(target);
            }
        }
        CloseHandle(process);
    } while (Process32NextW(snapshot,&entry));
    CloseHandle(snapshot);
    if (launcher_failed) throw std::runtime_error("Setup could not stop the selected WorldOverhaul launcher within 10 seconds. Close it manually before retrying.");
    if (busy) throw std::runtime_error("The selected game is still running, or a game/launcher process could not be inspected. Close it before retrying. Setup does not stop the game.");
    // Inspect only files owned by this MSI, not arbitrary user content in the tree.
    MSIHANDLE database=MsiGetActiveDatabase(h), view=0;
    if (MsiDatabaseOpenViewW(database,L"SELECT `File`.`FileName`, `Component`.`Directory_` FROM `File`, `Component` WHERE `File`.`Component_` = `Component`.`Component`",&view) != ERROR_SUCCESS) {
        MsiCloseHandle(database); throw std::runtime_error("Cannot inspect installer file destinations.");
    }
    MsiViewExecute(view,0); MSIHANDLE row=0; bool unsafe=false;
    while (MsiViewFetch(view,&row)==ERROR_SUCCESS) {
        wchar_t filename[1024],directory[1024],target[32768]; DWORD a=1024,b=1024,c=32768;
        MsiRecordGetStringW(row,1,filename,&a); MsiRecordGetStringW(row,2,directory,&b);
        if (MsiGetTargetPathW(h,directory,target,&c)!=ERROR_SUCCESS) unsafe=true;
        else {
            std::wstring longname(filename); auto pipe=longname.find(L'|'); if(pipe!=std::wstring::npos) longname=longname.substr(pipe+1);
            fs::path path=fs::path(target)/longname;
            try { reject_links(path); } catch(...) { unsafe=true; }
            if (fs::exists(path) && path.extension()!=L".ini") {
                HANDLE existing=CreateFileW(path.c_str(),GENERIC_READ,0,nullptr,OPEN_EXISTING,0,nullptr);
                if(existing==INVALID_HANDLE_VALUE) unsafe=true; else CloseHandle(existing);
            }
        }
        MsiCloseHandle(row);
    }
    MsiCloseHandle(view); MsiCloseHandle(database);
    if (unsafe) throw std::runtime_error("An installed file is locked, inaccessible, or uses a symbolic link. Close the game and launcher and check destination permissions before retrying.");
#ifdef WO_CLEAN_RELEASE
    if (property(h,L"Installed").empty() && _wcsicmp(property(h,L"REMOVE").c_str(),L"ALL")) {
        // Do not remove the MSI currently supplying the embedded cabinet.
        auto source = property(h,L"OriginalDatabase");
        if (!source.empty()) {
            for (auto p = full(source); !p.empty(); p = p.parent_path()) {
                if (equal(p,destination)) throw std::runtime_error("Move this clean-release MSI outside the WorldOverhaul folder before installing.");
                if (p == p.parent_path()) break;
            }
        }
        set(h,L"CleanWorldOverhaul",exe.wstring());
    }
#endif
}
UINT error(MSIHANDLE h,const std::exception& e,bool execution) {
    std::string message=e.what();
    int length=MultiByteToWideChar(CP_UTF8,0,message.data(),static_cast<int>(message.size()),nullptr,0);
    std::wstring wide(length,L'\0');
    MultiByteToWideChar(CP_UTF8,0,message.data(),static_cast<int>(message.size()),wide.data(),length);
    if (!MsiGetMode(h,MSIRUNMODE_SCHEDULED)) {
        MsiSetPropertyW(h,L"SELECTIONVALID",L""); MsiSetPropertyW(h,L"VALIDATIONERROR",wide.c_str());
    }
    if(execution) {
        MSIHANDLE record=MsiCreateRecord(0); MsiRecordSetStringW(record,0,wide.c_str());
        MsiProcessMessage(h,INSTALLMESSAGE_ERROR,record); MsiCloseHandle(record);
    }
    return execution ? ERROR_INSTALL_FAILURE : ERROR_SUCCESS;
}
}
extern "C" __declspec(dllexport) UINT __stdcall InitializeInstaller(MSIHANDLE h) {
    try { initialize(h); return ERROR_SUCCESS; } catch(const std::exception& e) { return error(h,e,true); }
}
// Read-only identity probe used by the offline installer tests. It reports the
// interactive user this setup resolves for the Steam shortcut, plus the same
// allow/deny decision the shortcut actions make, without writing to Steam or to
// the durable state, so the harness can call it directly.
extern "C" __declspec(dllexport) UINT __stdcall ProbeUserIdentity(MSIHANDLE h) {
    try {
        soft_set(h, L"WORLDOVERHAULUSERSID", token_user_sid());
        std::wstring reason;
        const bool allowed = steam_user_allowed(reason);
        soft_set(h, L"WORLDOVERHAULUSERALLOWED", allowed ? L"1" : L"0");
        soft_set(h, L"WORLDOVERHAULUSERREASON", reason);
        return ERROR_SUCCESS;
    } catch(const std::exception& e) { return error(h,e,false); }
}
extern "C" __declspec(dllexport) UINT __stdcall BrowseGame(MSIHANDLE h) {
    // Cancel leaves GAMEEXE and every selection property untouched: the UI controls
    // that read BROWSESELECTED must not validate or navigate for a canceled dialog.
    try {
        set(h,L"BROWSESELECTED",L"");
        wchar_t selected[32768]{}; OPENFILENAMEW dialog{}; dialog.lStructSize=sizeof(dialog);
        dialog.lpstrFile=selected; dialog.nMaxFile=32768;
        dialog.lpstrFilter=L"Soviet Republic (SOVIET64.exe)\0SOVIET64.exe\0Executable files\0*.exe\0\0";
        dialog.lpstrTitle=L"Select the game's SOVIET64.exe";
        dialog.Flags=OFN_FILEMUSTEXIST|OFN_PATHMUSTEXIST|OFN_NOCHANGEDIR;
        if(GetOpenFileNameW(&dialog)) {
            set(h,L"GAMEEXE",selected);
            set(h,L"STEAMGAMECHOICE",L"");
            set(h,L"BROWSESELECTED",L"1");
        }
        return ERROR_SUCCESS;
    } catch(const std::exception& e) { return error(h,e,false); }
}
extern "C" __declspec(dllexport) UINT __stdcall ValidateSelection(MSIHANDLE h) {
    try { validate(h,false); set(h,L"VALIDATIONERROR",L""); set(h,L"SELECTIONVALID",L"1"); return ERROR_SUCCESS; }
    catch(const std::exception& e) { return error(h,e,false); }
}
extern "C" __declspec(dllexport) UINT __stdcall DetectSteam(MSIHANDLE h) {
    // Read-only discovery of the game and of every Steam client/account that
    // could own the shortcut. Never fails setup: the operator can always browse.
    try {
        std::vector<std::string> registered;
        std::wstring previous = property(h, L"REGISTEREDGAME");
        if (!previous.empty()) registered.push_back(steam_integration::to_utf8(previous));
        std::vector<fs::path> games = steam_integration::detect_game_executables(registered, steam_integration::steam_roots());
        set(h, L"STEAMGAMECOUNT", std::to_wstring(games.size()));
        set(h, L"STEAMGAMEOVERFLOW", games.size() > 8 ? L"1" : L"");
        for (size_t index = 0; index < games.size() && index < 8; ++index)
            set(h, (L"STEAMGAME" + std::to_wstring(index + 1)).c_str(), games[index].wstring());
        // Preselect only a real Windows x64 game executable: a lone stale or
        // malformed file must fall back to the explicit selection page instead of
        // being reviewed as if it were already valid.
        std::error_code candidate_error;
        if (property(h, L"GAMEEXE").empty() && games.size() == 1 &&
            fs::is_regular_file(games[0], candidate_error) && x64_game_executable(games[0])) {
            set(h, L"GAMEEXE", games[0].wstring());
            set(h, L"STEAMGAMECHOICE", L"1");
            set(h, L"INSTALLFOLDER", (games[0].parent_path() / L"WorldOverhaul").wstring() + L"\\");
        }
        // One resolved path is reviewed directly on the setup page instead of
        // forcing a choice; that page keeps a Change button back to the list.
        set(h, L"STEAMDIRECTREVIEW", property(h, L"GAMEEXE").empty() ? L"" : L"1");
        std::vector<steam_integration::Target> targets = steam_targets();
        set(h, L"STEAMTARGETCOUNT", std::to_wstring(targets.size()));
        set(h, L"STEAMTARGETOVERFLOW", targets.size() > 8 ? L"1" : L"");
        for (size_t index = 0; index < targets.size() && index < 8; ++index) {
            std::wstring suffix = std::to_wstring(index + 1);
            set(h, (L"STEAMTARGETLABEL" + suffix).c_str(), steam_integration::to_wide(targets[index].label()));
            set(h, (L"STEAMTARGETROOT" + suffix).c_str(), targets[index].root.wstring());
            set(h, (L"STEAMTARGETACCOUNT" + suffix).c_str(), steam_integration::to_wide(targets[index].account));
        }
        set(h, L"STEAMTARGETCHOICE", targets.empty() ? L"" : L"1");
        if (targets.size() == 1) {
            set(h, L"STEAMROOT", targets[0].root.wstring());
            set(h, L"STEAMACCOUNT", steam_integration::to_wide(targets[0].account));
            set(h, L"STEAMTARGETINFO", steam_integration::to_wide(targets[0].label()));
            set(h, L"STEAMNEEDSACCOUNT", L"");
        } else if (targets.size() > 1) {
            // Ambiguous client or account: the setup page guides an explicit choice.
            set(h, L"STEAMROOT", L"");
            set(h, L"STEAMACCOUNT", L"");
            set(h, L"STEAMTARGETINFO", L"choose the Steam account on the next page");
            set(h, L"STEAMNEEDSACCOUNT", L"1");
        } else {
            set(h, L"STEAMROOT", L"");
            set(h, L"STEAMACCOUNT", L"");
            set(h, L"STEAMTARGETINFO", L"");
            set(h, L"STEAMNEEDSACCOUNT", L"");
        }
        return ERROR_SUCCESS;
    } catch (const std::exception& e) {
        soft_set(h, L"STEAMGAMECOUNT", L"0");
        soft_set(h, L"STEAMGAMEOVERFLOW", L"");
        soft_set(h, L"STEAMTARGETCOUNT", L"0");
        soft_set(h, L"STEAMTARGETOVERFLOW", L"");
        soft_set(h, L"STEAMNEEDSACCOUNT", L"");
        soft_set(h, L"STEAMDIRECTREVIEW", L"");
        soft_set(h, L"STEAMMESSAGE", wide_reason(e));
        return ERROR_SUCCESS;
    }
}
extern "C" __declspec(dllexport) UINT __stdcall ApplySteamSelection(MSIHANDLE h) {
    // Translate an explicit click on a detected installation into GAMEEXE. Only a
    // candidate button sets STEAMGAMECHOICE in the same event list, so a path the
    // user typed or browsed is never overwritten by a stale index.
    try {
        std::wstring choice = property(h, L"STEAMGAMECHOICE");
        if (choice.size() == 1 && choice[0] >= L'1' && choice[0] <= L'8') {
            std::wstring candidate = property(h, (L"STEAMGAME" + choice).c_str());
            if (!candidate.empty()) set(h, L"GAMEEXE", candidate);
        }
        return ERROR_SUCCESS;
    } catch (const std::exception& e) { return error(h, e, false); }
}
extern "C" __declspec(dllexport) UINT __stdcall ApplySteamTarget(MSIHANDLE h) {
    try {
        // An explicit click on one of the detected clients wins, so a stale or
        // unused edit field can never displace a deliberate choice.
        std::wstring choice = property(h, L"STEAMTARGETCHOICE");
        if (choice.size() == 1 && choice[0] >= L'1' && choice[0] <= L'8') {
            std::wstring root = property(h, (L"STEAMTARGETROOT" + choice).c_str());
            std::wstring account = property(h, (L"STEAMTARGETACCOUNT" + choice).c_str());
            if (!root.empty() && !account.empty()) {
                set(h, L"STEAMROOT", root);
                set(h, L"STEAMACCOUNT", account);
                set(h, L"STEAMNEEDSACCOUNT", L"");
                set(h, L"STEAMTARGETINFO", property(h, (L"STEAMTARGETLABEL" + choice).c_str()));
                set(h, L"STEAMMESSAGE", L"");
                return ERROR_SUCCESS;
            }
        }
        // No usable detected candidate. More Steam clients or accounts can exist
        // than the eight rows list, so a folder and account id entered directly
        // are the route past the cap. Nothing is guessed: both must be present,
        // and the rest of the wizard resolves and verifies them as usual.
        std::wstring typed_root = property(h, L"STEAMROOT");
        std::wstring typed_account = property(h, L"STEAMACCOUNT");
        if (!typed_root.empty() && !typed_account.empty()) {
            set(h, L"STEAMNEEDSACCOUNT", L"");
            set(h, L"STEAMTARGETINFO", typed_root + L" / " + typed_account);
            set(h, L"STEAMMESSAGE", L"");
            return ERROR_SUCCESS;
        }
        set(h, L"STEAMMESSAGE", L"Choose a Steam client and account before continuing; nothing was changed yet.");
        return ERROR_SUCCESS;
    } catch (const std::exception& e) { return error(h, e, false); }
}
// Remove only entries whose recorded launcher belongs to this installation.
// The durable state may contain other WorldOverhaul installations, so this is
// deliberately narrower than "every entry this user owns".
std::wstring remove_owned_shortcuts(MSIHANDLE h, bool* problem = nullptr) {
    const auto failure = [problem](const std::wstring& text) {
        if (problem) *problem = true;
        return text;
    };
    std::wstring reason;
    if (!steam_user_allowed(reason)) return failure(reason);
    fs::path state = steam_state_file();
    if (state.empty()) return failure(L"Windows could not locate the user's local application data, so no Steam shortcut was removed.");
    std::vector<fs::path> launchers = owned_launchers(h);
    if (launchers.empty()) return failure(L"Setup could not identify this installation's launcher, so no Steam shortcut was removed.");
    steam_integration::State owned = steam_integration::load_state(state);
    // Only this installation's own clients, plus the client a valid pending
    // journal names. Closing a client that merely exists on the machine - or one
    // another WorldOverhaul install recorded - would interrupt an unrelated
    // Steam session for no reason.
    std::vector<fs::path> roots = owned_state_roots(owned, launchers);
    const fs::path pending_root =
        steam_integration::journal_target_root(steam_integration::to_wide(steam_integration::journal_path(state)));
    if (!pending_root.empty()) roots.push_back(pending_root);
    roots = dedupe_paths(std::move(roots));
    if (roots.empty()) return failure(L"Setup could not identify a Steam client for the recorded shortcut, so no removal was attempted.");
    std::wstring blocked;
    for (const fs::path& root : roots) {
        std::vector<steam_integration::SteamProcess> running = steam_integration::running_steam(root);
        if (running.empty()) continue;
        steam_integration::request_graceful_close(running);
        if (!steam_integration::wait_for_exit(running, 15)) {
            if (problem) *problem = true;
            blocked += L"Steam is running for " + root.wstring() + L"; its WorldOverhaul shortcut was left in place. Close Steam and run setup again to retry.\n";
        }
    }
    // Recovery may rewrite Steam's catalogue and artwork, so it only runs once
    // every candidate client is confirmed stopped. Nothing is touched otherwise.
    if (!blocked.empty())
        return failure(blocked + L"Nothing was changed. Close Steam and run setup again to retry.");
    steam_integration::Outcome recovery = steam_integration::recover_scoped(
        steam_integration::to_wide(steam_integration::journal_path(state)), state, roots);
    if (!recovery.ok) return failure(L"The interrupted Steam write could not be recovered: " + wide_text(recovery.message) + L"\nNothing else was changed.");
    owned = steam_integration::load_state(state);
    std::size_t removed = 0;
    std::wstring messages = blocked;
    for (const steam_integration::StateEntry& record : owned.entries) {
        if (!launcher_matches(record.launcher, launchers)) continue;
        if (record.root.empty() || record.account.empty()) continue;
        steam_integration::Target target{steam_integration::to_wide(record.root), record.account};
        std::vector<steam_integration::SteamProcess> running = steam_integration::running_steam(target.root);
        if (!running.empty()) {
            if (problem) *problem = true;
            messages += L"Steam is running, so its WorldOverhaul shortcut was left in place. Close Steam and run setup again to retry.\n";
            continue;
        }
        steam_integration::Outcome outcome = steam_integration::remove_shortcut(
            target, steam_integration::to_wide(record.launcher), state, steam_backup_dir());
        if (outcome.ok) ++removed;
        else if (problem) *problem = true;
        messages += wide_text(outcome.message) + L"\n";
    }
    if (removed) messages = L"Removed " + std::to_wstring(removed) + L" installer-owned WorldOverhaul Steam shortcut(s).\n" + messages;
    if (messages.empty()) messages = L"No matching WorldOverhaul Steam shortcut was found.";
    return messages;
}

extern "C" __declspec(dllexport) UINT __stdcall PrepareSteamClose(MSIHANDLE h) {
    // Steam is asked to close itself with a bounded wait. Without an explicit
    // click nothing is terminated; the UI then offers retry, force close or skip.
    try {
        soft_set(h, L"STEAMRUNNING", L"0");
        soft_set(h, L"STEAMMESSAGE", L"");
        if (!flag(h, L"ADDSTEAM")) {
            // The user may have clicked Skip after a previous close attempt. Keep
            // the restore obligation instead of pretending Steam was never closed.
            if (is_one(h, L"STEAMCLOSEDBYINSTALLER")) soft_set(h, L"STEAMNEEDSRESTART", L"1");
            return ERROR_SUCCESS;
        }
        steam_integration::Target target;
        std::wstring reason;
        if (!select_target(h, target, reason) || target.root.empty()) {
            soft_set(h, L"STEAMMESSAGE", reason);
            return ERROR_SUCCESS;
        }
        set(h, L"STEAMROOT", target.root.wstring());
        set(h, L"STEAMACCOUNT", steam_integration::to_wide(target.account));
        std::vector<steam_integration::SteamProcess> running = steam_integration::running_steam(target.root);
        if (running.empty()) {
            soft_set(h, L"STEAMMESSAGE", L"Steam is not running.");
            return ERROR_SUCCESS;
        }
        set(h, L"STEAMMESSAGE", L"Waiting up to 30 seconds for Steam to close...");
        // Retry only waits. Steam may finish closing while the retry page is
        // open; another -shutdown invocation can otherwise launch it again.
        if (!is_one(h, L"STEAMCLOSEDBYINSTALLER"))
            steam_integration::request_graceful_close(running);
        // The obligation is recorded with the request, not with the result: a
        // client that ignores or half-finishes the close is still down for this
        // run, and the launcher must not start before Steam is confirmed
        // signed in again.
        soft_set(h, L"STEAMCLOSEDBYINSTALLER", L"1");
        soft_set(h, L"STEAMNEEDSRESTART", L"1");
        if (steam_integration::wait_for_exit(running, 30)) {
            soft_set(h, L"STEAMMESSAGE", L"Steam closed cleanly.");
            return ERROR_SUCCESS;
        }
        soft_set(h, L"STEAMRUNNING", L"1");
        soft_set(h, L"STEAMMESSAGE", L"Steam has not been confirmed closed after 30 seconds. Wait again, force it closed, or skip the Steam shortcut.");
        return ERROR_SUCCESS;
    } catch (const std::exception& e) {
        soft_set(h, L"STEAMRUNNING", L"1");
        soft_set(h, L"STEAMNEEDSRESTART", L"1");
        soft_set(h, L"STEAMMESSAGE", wide_reason(e));
        return ERROR_SUCCESS;
    }
}
extern "C" __declspec(dllexport) UINT __stdcall ForceCloseSteam(MSIHANDLE h) {
    // Explicit user choice only, and only this user's Steam client for the
    // selected root; games and unrelated processes are never touched.
    try {
        if (!flag(h, L"ADDSTEAM")) { soft_set(h, L"STEAMRUNNING", L"0"); return ERROR_SUCCESS; }
        steam_integration::Target target;
        std::wstring reason;
        if (!select_target(h, target, reason)) {
            soft_set(h, L"STEAMRUNNING", L"0");
            soft_set(h, L"STEAMMESSAGE", reason);
            return ERROR_SUCCESS;
        }
        std::vector<steam_integration::SteamProcess> running = steam_integration::running_steam(target.root);
        // Recorded with the request: a forced close that does not finish still
        // leaves the client down.
        soft_set(h, L"STEAMCLOSEDBYINSTALLER", L"1");
        soft_set(h, L"STEAMNEEDSRESTART", L"1");
        steam_integration::force_close(running);
        bool exited = steam_integration::wait_for_exit(running, 20);
        soft_set(h, L"STEAMRUNNING", exited ? L"0" : L"1");
        soft_set(h, L"STEAMMESSAGE", exited ? L"Steam was closed." : L"Steam is still running.");
        return ERROR_SUCCESS;
    } catch (const std::exception& e) {
        soft_set(h, L"STEAMRUNNING", L"1");
        soft_set(h, L"STEAMNEEDSRESTART", L"1");
        soft_set(h, L"STEAMMESSAGE", wide_reason(e));
        return ERROR_SUCCESS;
    }
}
extern "C" __declspec(dllexport) UINT __stdcall RegisterSteamShortcut(MSIHANDLE h) {
    // Runs only from the successful full-UI exit dialog, after the files are in
    // place. Optional by construction: the installation never fails here.
    try {
        if (!flag(h, L"ADDSTEAM")) return ERROR_SUCCESS;
        if (property(h, L"UILevel") != L"5") return ERROR_SUCCESS;
        if (!property(h, L"REMOVE").empty()) return ERROR_SUCCESS;
        if (!property(h, L"HELPERGAME").empty()) return ERROR_SUCCESS;
        // A selected integration always requires the restart gate, even when
        // registration later fails, so the launcher cannot start before Steam
        // is confirmed running and signed in.
        soft_set(h, L"STEAMNEEDSRESTART", L"1");
        soft_set(h, L"STEAMREGISTERED", L"");
        std::wstring reason;
        if (!steam_user_allowed(reason)) { report(h, reason, false); return ERROR_SUCCESS; }
        fs::path state = steam_state_file();
        if (state.empty()) { report(h, L"Windows could not locate the user's local application data, so no Steam shortcut was added.", true); return ERROR_SUCCESS; }
        steam_integration::Target target;
        if (!select_target(h, target, reason)) { report(h, reason, false); return ERROR_SUCCESS; }
        set(h, L"STEAMROOT", target.root.wstring());
        set(h, L"STEAMACCOUNT", steam_integration::to_wide(target.account));
        std::vector<steam_integration::SteamProcess> running = steam_integration::running_steam(target.root);
        if (!running.empty()) {
            steam_integration::request_graceful_close(running);
            // Recorded with the request: the client is asked to close here even
            // before the catalogue write, and the obligation stands if this
            // attempt is abandoned.
            soft_set(h, L"STEAMCLOSEDBYINSTALLER", L"1");
            soft_set(h, L"STEAMNEEDSRESTART", L"1");
            if (!steam_integration::wait_for_exit(running, 10)) {
                report(h, L"Steam is running again, so the shortcut was not added. The installation is complete; run setup again to retry.", true);
                return ERROR_SUCCESS;
            }
        }
        steam_integration::Outcome recovery = steam_integration::recover_scoped(
            steam_integration::to_wide(steam_integration::journal_path(state)), state, {target.root});
        if (!recovery.ok) {
            report(h, L"The interrupted Steam write could not be recovered safely: " + wide_text(recovery.message) + L" Nothing else was changed.", true);
            return ERROR_SUCCESS;
        }
        const fs::path folder = full(property(h, L"INSTALLFOLDER"));
        steam_integration::Install install;
        install.launcher = folder / L"worldOverhaul.exe";
        install.start_dir = folder;
        install.artwork_dir = folder / L"steam-artwork";
        steam_integration::Outcome outcome = steam_integration::register_shortcut(target, install, state, steam_backup_dir(), false);
        if (outcome.ok) soft_set(h, L"STEAMREGISTERED", L"1");
        report(h, steam_integration::to_wide(outcome.message), !outcome.ok);
        return ERROR_SUCCESS;
    } catch (const std::exception& e) {
        report(h, wide_reason(e), true);
        return ERROR_SUCCESS;
    }
}
// The restart gate never infers sign-in from a process or from the profile
// directory an earlier session left behind, so the player is asked to confirm
// it. Retry continues, Cancel finishes without starting the launcher. Returns
// true only when the player confirmed the client is signed in.
bool confirm_steam_signed_in(const std::wstring& detail) {
    std::wstring text = detail;
    if (!text.empty()) text += L"\n\n";
    text += L"Setup restarted Steam. When Steam shows that you are signed in to the selected account, "
            L"then choose Retry to continue; choose Cancel to finish without starting WorldOverhaul.";
    return MessageBoxW(nullptr, text.c_str(), L"WorldOverhaul Steam setup",
                       MB_RETRYCANCEL | MB_ICONINFORMATION) == IDRETRY;
}
extern "C" __declspec(dllexport) UINT __stdcall RestartSteam(MSIHANDLE h) {
    // Post-registration gate. The process is restarted through the remembered
    // client root; process startup alone is not treated as sign-in readiness.
    try {
        if (!is_one(h, L"STEAMNEEDSRESTART")) return ERROR_SUCCESS;
        if (!property(h, L"REMOVE").empty() || !property(h, L"HELPERGAME").empty()) return ERROR_SUCCESS;
        std::wstring reason;
        if (!steam_user_allowed(reason)) {
            soft_set(h, L"STEAMREADY", L"0");
            soft_set(h, L"STEAMMESSAGE", reason);
            return ERROR_SUCCESS;
        }
        steam_integration::Target target;
        if (!select_target(h, target, reason)) {
            soft_set(h, L"STEAMREADY", L"0");
            soft_set(h, L"STEAMMESSAGE", reason);
            return ERROR_SUCCESS;
        }
        set(h, L"STEAMROOT", target.root.wstring());
        set(h, L"STEAMACCOUNT", steam_integration::to_wide(target.account));
        steam_integration::LaunchOutcome outcome = steam_integration::restart_steam(target, 60);
        // A started client is not a signed-in one, so readiness is whatever the
        // player confirms here - never something inferred from the process.
        const bool ready = outcome.ok && confirm_steam_signed_in(steam_integration::to_wide(outcome.message));
        soft_set(h, L"STEAMREADY", ready ? L"1" : L"0");
        soft_set(h, L"STEAMLAUNCHALLOWED", ready ? L"1" : L"0");
        soft_set(h, L"STEAMMESSAGE", ready ? L"Steam is running and the selected account is signed in."
                                           : steam_integration::to_wide(outcome.message));
        if (!ready) report(h, steam_integration::to_wide(outcome.message), true);
        return ERROR_SUCCESS;
    } catch (const std::exception& e) {
        soft_set(h, L"STEAMREADY", L"0");
        soft_set(h, L"STEAMLAUNCHALLOWED", L"0");
        soft_set(h, L"STEAMMESSAGE", wide_reason(e));
        return ERROR_SUCCESS;
    }
}
extern "C" __declspec(dllexport) UINT __stdcall RetrySteamIntegration(MSIHANDLE h) {
    // Reachable from MaintenanceDlg: a genuine retry path when the original
    // post-install registration could not run because Steam was still open.
    try {
        if (property(h, L"UILevel") != L"5" || !property(h, L"REMOVE").empty() || !property(h, L"HELPERGAME").empty())
            return ERROR_SUCCESS;
        std::wstring reason;
        if (!steam_user_allowed(reason)) { MessageBoxW(nullptr, reason.c_str(), L"WorldOverhaul Steam setup", MB_OK | MB_ICONINFORMATION); return ERROR_SUCCESS; }
        fs::path state = steam_state_file();
        if (state.empty()) { MessageBoxW(nullptr, L"Windows could not locate your local application data.", L"WorldOverhaul Steam setup", MB_OK | MB_ICONERROR); return ERROR_SUCCESS; }
        steam_integration::Target target;
        if (!select_target(h, target, reason)) { MessageBoxW(nullptr, reason.c_str(), L"WorldOverhaul Steam setup", MB_OK | MB_ICONINFORMATION); return ERROR_SUCCESS; }
        std::vector<steam_integration::SteamProcess> running = steam_integration::running_steam(target.root);
        if (!running.empty()) {
            steam_integration::request_graceful_close(running);
            // Recorded with the request, exactly as on the exit dialog: if this
            // retry gives up after the client is down, Steam still has to be
            // brought back before anything else runs.
            soft_set(h, L"STEAMCLOSEDBYINSTALLER", L"1");
            soft_set(h, L"STEAMNEEDSRESTART", L"1");
            if (!steam_integration::wait_for_exit(running, 10)) {
                if (MessageBoxW(nullptr, L"Steam is still running. Forcing it closed interrupts downloads and any running Steam game. Force it closed anyway?", L"WorldOverhaul Steam setup", MB_YESNO | MB_ICONWARNING) != IDYES)
                    return ERROR_SUCCESS;
                steam_integration::force_close(running);
                if (!steam_integration::wait_for_exit(running, 20)) {
                    MessageBoxW(nullptr, L"Steam is still running. Close it and run setup again.", L"WorldOverhaul Steam setup", MB_OK | MB_ICONERROR);
                    return ERROR_SUCCESS;
                }
            }
        }
        steam_integration::Outcome recovery = steam_integration::recover_scoped(
            steam_integration::to_wide(steam_integration::journal_path(state)), state, {target.root});
        if (!recovery.ok) {
            MessageBoxW(nullptr, (L"The interrupted Steam write could not be recovered safely: " + wide_text(recovery.message) + L" Nothing else was changed.").c_str(), L"WorldOverhaul Steam setup", MB_OK | MB_ICONERROR);
            return ERROR_SUCCESS;
        }
        const fs::path folder = full(property(h, L"INSTALLFOLDER"));
        steam_integration::Install install;
        install.launcher = folder / L"worldOverhaul.exe";
        install.start_dir = folder;
        install.artwork_dir = folder / L"steam-artwork";
        steam_integration::Outcome outcome = steam_integration::register_shortcut(target, install, state, steam_backup_dir(), false);
        if (!outcome.ok) {
            MessageBoxW(nullptr, steam_integration::to_wide(outcome.message).c_str(), L"WorldOverhaul Steam setup", MB_OK | MB_ICONERROR);
            return ERROR_SUCCESS;
        }
        soft_set(h, L"STEAMNEEDSRESTART", L"1");
        steam_integration::LaunchOutcome launch = steam_integration::restart_steam(target, 60);
        const std::wstring text =
            steam_integration::to_wide(outcome.message) + L"\n\n" + steam_integration::to_wide(launch.message);
        // The same confirmation as the exit dialog: the registered write is
        // reported, and sign-in is the player's to confirm rather than inferred.
        const bool ready = launch.ok && confirm_steam_signed_in(text);
        soft_set(h, L"STEAMREADY", ready ? L"1" : L"0");
        soft_set(h, L"STEAMLAUNCHALLOWED", ready ? L"1" : L"0");
        if (!launch.ok)
            MessageBoxW(nullptr, text.c_str(), L"WorldOverhaul Steam setup", MB_OK | MB_ICONWARNING);
        return ERROR_SUCCESS;
    } catch (const std::exception& e) {
        MessageBoxW(nullptr, wide_reason(e).c_str(), L"WorldOverhaul Steam setup", MB_OK | MB_ICONERROR);
        return ERROR_SUCCESS;
    }
}
extern "C" __declspec(dllexport) UINT __stdcall RemoveSteamShortcut(MSIHANDLE h) {
    // Uninstall cleanup: remove only entries recorded for this installation and
    // still pointing at its launcher.
    try {
        report_if_needed(h, remove_owned_shortcuts(h), false);
        return ERROR_SUCCESS;
    } catch (const std::exception& e) {
        report(h, wide_reason(e), true);
        return ERROR_SUCCESS;
    }
}
extern "C" __declspec(dllexport) UINT __stdcall RemoveSteamShortcutInteractive(MSIHANDLE h) {
    // Reachable retry from the selection page or maintenance page after an
    // earlier cleanup could not run because Steam was open.
    try {
        bool problem = false;
        std::wstring message = remove_owned_shortcuts(h, &problem);
        MessageBoxW(nullptr, message.c_str(), L"WorldOverhaul Steam cleanup",
                    MB_OK | (problem ? MB_ICONWARNING : MB_ICONINFORMATION));
        // The retry button stays available while an owned shortcut is still on
        // record, so a cleanup that could not finish can be retried later.
        soft_set(h, L"STEAMCLEANUPNEEDED", problem ? L"1" : L"");
        return ERROR_SUCCESS;
    } catch (const std::exception& e) {
        MessageBoxW(nullptr, wide_reason(e).c_str(), L"WorldOverhaul Steam cleanup", MB_OK | MB_ICONERROR);
        return ERROR_SUCCESS;
    }
}
extern "C" __declspec(dllexport) UINT __stdcall ValidateInstallation(MSIHANDLE h) {
    try { validate(h,true); return ERROR_SUCCESS; } catch(const std::exception& e) { return error(h,e,true); }
}
#ifdef WO_CLEAN_RELEASE
extern "C" __declspec(dllexport) UINT __stdcall CleanWorldOverhaul(MSIHANDLE h) {
    // This export does not exist in ordinary installers. It can only run inside
    // the deferred installation transaction, never through a UI control event.
    if (!MsiGetMode(h,MSIRUNMODE_SCHEDULED)) return ERROR_INSTALL_FAILURE;
    try {
        auto exe = full(property(h,L"CustomActionData"));
        MSIHANDLE record=MsiCreateRecord(1);
        MsiRecordSetStringW(record,0,L"Clean release: permanently removing [1] before InstallFiles.");
        MsiRecordSetStringW(record,1,(exe.parent_path()/L"WorldOverhaul").c_str());
        MsiProcessMessage(h,INSTALLMESSAGE_INFO,record); MsiCloseHandle(record);
        clean_release::remove_existing(exe);
        return ERROR_SUCCESS;
    } catch(const std::exception& e) { return error(h,e,true); }
}
#endif
extern "C" __declspec(dllexport) UINT __stdcall LaunchWorldOverhaul(MSIHANDLE h) {
    // This entry point is called only by Finish on the successful full-UI exit dialog.
    if (property(h,L"WIXUI_EXITDIALOGOPTIONALCHECKBOX")!=L"1" ||
        !property(h,L"Installed").empty() || !property(h,L"HELPERGAME").empty() ||
        _wcsicmp(property(h,L"REMOVE").c_str(),L"ALL")==0 || property(h,L"UILevel")!=L"5") return ERROR_SUCCESS;
    // Steam must be running and signed in again when setup closed it. A started
    // process is not proof of a usable client, so the gate uses the readiness
    // result computed after the catalogue write rather than the launch attempt.
    if (property(h,L"STEAMNEEDSRESTART")==L"1" && property(h,L"STEAMREADY")!=L"1") {
        std::wstring gate=property(h,L"STEAMMESSAGE");
        if (gate.empty()) gate=L"Steam has not been restarted and signed in yet, so WorldOverhaul was not started. Open Steam, sign in, then start WorldOverhaul from its shortcut.";
        MessageBoxW(nullptr,gate.c_str(),L"WorldOverhaul installed",MB_OK|MB_ICONINFORMATION);
        return ERROR_SUCCESS;
    }
    try {
        const fs::path folder=full(property(h,L"INSTALLFOLDER"));
        const fs::path executable=folder/L"worldOverhaul.exe";
        reject_links(executable);
        // A normally started MSI retains an unelevated client UI. If the user
        // explicitly elevated that client too, do not propagate admin privileges.
        if (!GetProcAddress(GetModuleHandleW(L"ntdll.dll"),"wine_get_version")) {
            HANDLE token=nullptr; TOKEN_ELEVATION elevation{}; DWORD size=0;
            if (!OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&token)) throw std::runtime_error("Cannot verify launcher privileges. Open WorldOverhaul from its shortcut.");
            BOOL queried=GetTokenInformation(token,TokenElevation,&elevation,sizeof(elevation),&size);
            CloseHandle(token);
            if (!queried || elevation.TokenIsElevated) throw std::runtime_error("Installation completed. Setup was started as administrator; open WorldOverhaul from its shortcut to run it with normal user privileges.");
        }
        SHELLEXECUTEINFOW info{}; info.cbSize=sizeof(info); info.fMask=SEE_MASK_FLAG_NO_UI;
        info.lpVerb=L"open"; info.lpFile=executable.c_str(); info.lpDirectory=folder.c_str(); info.nShow=SW_SHOWNORMAL;
        if (!ShellExecuteExW(&info)) throw std::runtime_error("Installation completed, but the launcher could not start. Open WorldOverhaul from its shortcut.");
    } catch(const std::exception& e) {
        std::string text=e.what(); std::wstring message(text.begin(),text.end());
        MessageBoxW(nullptr,message.c_str(),L"WorldOverhaul installed",MB_OK|MB_ICONINFORMATION);
    }
    return ERROR_SUCCESS;
}
