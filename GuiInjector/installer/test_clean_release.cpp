// Destructive filesystem tests use only a freshly created, uniquely named fixture.
#include "clean_release.hpp"
#include <windows.h>
#include <winioctl.h>
#include <filesystem>
#include <fstream>
#include <functional>
#include <iostream>
#include <stdexcept>
#include <string>

namespace fs = std::filesystem;
void require(bool value, const char* why) { if (!value) throw std::runtime_error(why); }
void write(const fs::path& p, const char* text = "fixture") {
    fs::create_directories(p.parent_path());
    std::ofstream file(p);
    file << text;
    file.close();
    require(file.good(), "Cannot write fixture file");
}
void rejects(const std::function<void()>& action) {
    bool rejected = false;
    try { action(); } catch (const std::exception&) { rejected = true; }
    require(rejected, "Unsafe cleanup was accepted");
}
void game(const fs::path& p) {
    fs::create_directories(p.parent_path());
    IMAGE_DOS_HEADER dos{}; dos.e_magic = IMAGE_DOS_SIGNATURE; dos.e_lfanew = sizeof(dos);
    IMAGE_NT_HEADERS64 nt{}; nt.Signature = IMAGE_NT_SIGNATURE;
    nt.FileHeader.Machine = IMAGE_FILE_MACHINE_AMD64; nt.OptionalHeader.Magic = IMAGE_NT_OPTIONAL_HDR64_MAGIC;
    std::ofstream out(p, std::ios::binary);
    out.write(reinterpret_cast<const char*>(&dos), sizeof(dos));
    out.write(reinterpret_cast<const char*>(&nt), sizeof(nt));
}
void junction(const fs::path& link, const fs::path& target) {
    fs::create_directory(link);
    HANDLE h = CreateFileW(link.c_str(), GENERIC_WRITE, 0, nullptr, OPEN_EXISTING,
        FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_BACKUP_SEMANTICS, nullptr);
    require(h != INVALID_HANDLE_VALUE, "Junction fixture open failed");
    struct data {
        DWORD tag; WORD size, reserved, substitute_offset, substitute_length, print_offset, print_length;
        wchar_t text[32768];
    } value{};
    std::wstring substitute = L"\\??\\" + target.wstring();
    value.tag = IO_REPARSE_TAG_MOUNT_POINT;
    value.substitute_length = static_cast<WORD>(substitute.size() * sizeof(wchar_t));
    value.print_offset = value.substitute_length + sizeof(wchar_t);
    value.print_length = static_cast<WORD>(target.wstring().size() * sizeof(wchar_t));
    memcpy(value.text, substitute.c_str(), value.print_offset);
    memcpy(reinterpret_cast<char*>(value.text) + value.print_offset, target.c_str(), value.print_length + sizeof(wchar_t));
    value.size = 8 + value.print_offset + value.print_length + sizeof(wchar_t);
    DWORD bytes = 0;
    BOOL result = DeviceIoControl(h, FSCTL_SET_REPARSE_POINT, &value, value.size + 8, nullptr, 0, &bytes, nullptr);
    CloseHandle(h);
    require(result != FALSE, "Junction fixture creation failed");
}
int wmain(int argc, wchar_t** argv) {
    try {
        // Wine on a Linux filesystem has no NTFS junction controls and can
        // deny the DELETE open on a file whose Unix write bit is clear.
        const bool portable = argc == 3 && std::wstring(argv[2]) == L"--portable";
        require(argc == 2 || portable, "Supply an existing test-output parent directory [--portable]");
        const auto parent = fs::absolute(argv[1]).lexically_normal();
        require(fs::is_directory(parent), "Test-output parent is missing");
        const auto root = parent / (L"clean-release-fixture-" + std::to_wstring(GetCurrentProcessId()) + L"-" + std::to_wstring(GetTickCount64()));
        require(root.parent_path() == parent && fs::create_directory(root), "Fixture must be new and inside the test-output parent");
        const auto exe = root / L"Game space unicode \u00e9" / L"SOVIET64.exe";
        const auto target = exe.parent_path() / L"WorldOverhaul";
        game(exe); write(exe.parent_path() / "game-save", "keep");
        clean_release::remove_existing(exe); // Absent folder is a valid fresh install.
        fs::create_directory(target);
        clean_release::remove_existing(exe); // Wine must not reopen the pinned directory.
        require(!fs::exists(target), "Empty target was not removed");
        write(target / "config/component/deep/settings.ini");
        write(target / "config/launcher/settings.ini"); write(target / "logs/old.log"); write(target / "arbitrary-user-file");
        fs::create_directories(target / "empty/subfolder");
        if (!portable)
            require(SetFileAttributesW((target / "config/launcher/settings.ini").c_str(), FILE_ATTRIBUTE_READONLY), "Read-only fixture failed");
        clean_release::remove_existing(exe);
        require(!fs::exists(target) && fs::is_regular_file(exe) && fs::exists(exe.parent_path() / "game-save"), "Clean did not remove exactly the runtime folder");

        // More than one enumeration buffer. A failure below the wide directory
        // must leave even its first batch untouched, then succeed once unlocked.
        const auto wide = target / L"vfx/launcher";
        for (int i = 0; i < 320; ++i)
            write(wide / (L"texture \u00e9 " + std::to_wstring(i) + L".dds"));
        write(target / "state/keep.state");
        const auto busy = wide / "nested/unknown.dll";
        write(busy);
        HANDLE locked = CreateFileW(busy.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
        require(locked != INVALID_HANDLE_VALUE, "Locked fixture failed");
        rejects([&] { clean_release::remove_existing(exe); }); CloseHandle(locked);
        require(fs::exists(target / "state/keep.state") && fs::exists(busy), "Locked tree was partially deleted");
        for (int i = 0; i < 320; ++i)
            require(fs::exists(wide / (L"texture \u00e9 " + std::to_wstring(i) + L".dds")), "Locked tree lost a file");
        clean_release::remove_existing(exe);
        require(!fs::exists(target), "Cleanup missed a directory batch");

        const auto outside = root / "outside"; write(outside / "precious.txt", "keep");
        if (!portable) {
            write(target / "state/keep.state");
            junction(target / "link", outside);
            rejects([&] { clean_release::remove_existing(exe); });
            require(fs::exists(outside / "precious.txt") && fs::exists(target / "state/keep.state"), "Junction cleanup escaped or partially deleted");
            require(RemoveDirectoryW((target / "link").c_str()), "Cannot remove fixture junction itself");
            clean_release::remove_existing(exe);
            junction(target, outside);
            rejects([&] { clean_release::remove_existing(exe); });
            require(RemoveDirectoryW(target.c_str()), "Cannot remove root junction itself");
        }

        write(target / "keep.txt");
        rejects([&] { clean_release::remove_existing(target); });
        rejects([&] { clean_release::remove_existing(L"relative/SOVIET64.exe"); });
        write(exe, "not a PE");
        rejects([&] { clean_release::remove_existing(exe); });
        require(fs::exists(target / "keep.txt") && fs::exists(outside / "precious.txt"), "Invalid executable changed files");
        std::cout << "PASS: clean removal, absent and empty folders, Unicode/spaces, nested/unknown files, multiple batches, locked-tree preflight, invalid game/path, unrelated data preserved.\n";
        if (!portable) std::cout << "PASS: read-only file and root/nested NTFS junctions.\n";
        std::wcout << L"Retained isolated fixture: " << root << L"\n";
        return 0;
    } catch (const std::exception& e) { std::cerr << e.what() << '\n'; return 1; }
}
