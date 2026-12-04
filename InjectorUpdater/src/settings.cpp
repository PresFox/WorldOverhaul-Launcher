#include "settings.h"

#include "util.h"

#include <string_view>

namespace updater {
namespace {

constexpr std::string_view kUtf8Bom = "\xEF\xBB\xBF";

bool IsAsciiSpace(char c) {
    return c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\f' || c == '\v';
}

std::string_view Trim(std::string_view text) {
    std::size_t begin = 0;
    std::size_t end = text.size();
    while (begin < end && IsAsciiSpace(text[begin])) {
        ++begin;
    }
    while (end > begin && IsAsciiSpace(text[end - 1])) {
        --end;
    }
    return text.substr(begin, end - begin);
}

bool EqualsIgnoreCaseAscii(std::string_view left, std::string_view right) {
    return left.size() == right.size() && ToLowerAscii(left) == ToLowerAscii(right);
}

// Only key=value lines count as settings. Whitespace around '=' is harmless;
// former $TOKEN lines are never treated as active launcher settings.
std::string_view KeyOf(std::string_view line) {
    const std::string_view trimmed = Trim(line);
    const std::size_t equals = trimmed.find('=');
    return equals == std::string_view::npos ? std::string_view{} : Trim(trimmed.substr(0, equals));
}

bool IsComment(std::string_view trimmed) {
    return !trimmed.empty() && (trimmed.front() == '#' || trimmed.front() == ';');
}

std::string NewlineFor(const std::string& text) {
    return text.find("\r\n") != std::string::npos ? "\r\n" : "\n";
}

bool ValidateKey(const std::string& key, std::string& error) {
    const auto letter = [](char c) { return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'); };
    if (key.empty() || !letter(key.front()) ||
        key.find_first_not_of("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_") != std::string::npos) {
        error = "settings key must start with an ASCII letter and contain only letters, digits or underscores";
        return false;
    }
    return true;
}

bool ValidateSection(const std::string& section, std::string& error) {
    if (!section.empty()) {
        error = "launcher settings use a flat key=value file; section must be empty";
        return false;
    }
    return true;
}

}  // namespace

bool MigrateLauncherSettings(const std::wstring& runtime_root, std::string& error) {
    constexpr const char* relative = "config/launcher/settings.ini";
    if (!RevalidateLinkFreeRelativePath(runtime_root, relative, false, error)) return false;
    const auto destination = CombinePath(runtime_root, ToWide(relative));
    if (FileExists(destination)) return true;
    std::wstring source;
    for (const char* legacy : {"injector.ini", "config/gui_injector/injector.ini"}) {
        if (!RevalidateLinkFreeRelativePath(runtime_root, legacy, false, error)) return false;
        const auto candidate = CombinePath(runtime_root, ToWide(legacy));
        if (FileExists(candidate)) { source = candidate; break; }
    }
    if (source.empty()) return true;

    std::wstring temporary;
    try {
        if (QueryFileInfo(source).size > 64 * 1024) {
            error = "legacy launcher settings exceed 64 KiB";
            return false;
        }
        const auto original = ReadFileBytes(source);
        if (original.find('\0') != std::string::npos) {
            error = "legacy launcher settings contain a NUL byte";
            return false;
        }
        std::string converted;
        std::size_t position = 0;
        if (original.compare(0, kUtf8Bom.size(), kUtf8Bom) == 0) {
            converted += kUtf8Bom;
            position = kUtf8Bom.size();
        }
        while (position < original.size()) {
            const auto separator = original.find('\n', position);
            const auto end = separator == std::string::npos ? original.size() : separator;
            const bool crlf = end > position && original[end - 1] == '\r';
            const auto content_end = crlf ? end - 1 : end;
            const auto line = std::string_view(original).substr(position, content_end - position);
            const auto trimmed = Trim(line);
            if (trimmed.empty() || IsComment(trimmed)) {
                converted += line;
            } else {
                if (trimmed.front() != '$') {
                    error = "legacy launcher setting is not a token line";
                    return false;
                }
                const auto token_end = trimmed.find_first_of(" \t");
                std::string key = ToLowerAscii(trimmed.substr(1, token_end == std::string_view::npos ? trimmed.size() - 1 : token_end - 1));
                std::string value = token_end == std::string_view::npos ? "" : std::string(Trim(trimmed.substr(token_end)));
                const bool presence = key == "start" || key == "launchdebug" || key == "is_dev" || key == "dll_allowed";
                if (presence) {
                    if (!value.empty()) { error = "legacy launcher presence flag has an unexpected value"; return false; }
                    value = "1";
                } else if (token_end == std::string_view::npos) {
                    error = "legacy launcher setting is missing its value";
                    return false;
                }
                if (key == "start") key = "auto_start";
                else if (key == "launchdebug") key = "launch_debug";
                if (!ValidateKey(key, error)) return false;
                converted += line.substr(0, line.find_first_not_of(" \t"));
                converted += key + "=" + value;
            }
            if (crlf) converted += '\r';
            if (separator != std::string::npos) converted += '\n';
            position = separator == std::string::npos ? original.size() : separator + 1;
        }
        const auto temporary_relative = std::string(relative) + ".migrate-" + std::to_string(GetCurrentProcessId()) + "-" + std::to_string(GetTickCount64());
        if (!RevalidateLinkFreeRelativePath(runtime_root, temporary_relative, false, error)) return false;
        temporary = CombinePath(runtime_root, ToWide(temporary_relative));
        WriteFileBytes(temporary, converted);
        // No replacement flag: settings created concurrently always win.
        if (!MoveFileIfAbsent(temporary, destination)) {
            const auto failure = GetLastError();
            DeleteFileIfExists(temporary);
            if ((failure == ERROR_ALREADY_EXISTS || failure == ERROR_FILE_EXISTS) && FileExists(destination)) return true;
            error = "cannot migrate launcher settings: " + FormatWindowsError(failure);
            return false;
        }
        return true;
    } catch (const std::exception& failure) {
        if (!temporary.empty()) DeleteFileIfExists(temporary);
        error = failure.what();
        return false;
    }
}

bool SettingsContainsKey(const std::string& text, const std::string& section, const std::string& key) {
    std::string validation_error;
    if (!ValidateSection(section, validation_error) || !ValidateKey(key, validation_error)) return false;
    std::string_view body = text;
    if (body.size() >= kUtf8Bom.size() && body.compare(0, kUtf8Bom.size(), kUtf8Bom) == 0) {
        body.remove_prefix(kUtf8Bom.size());
    }
    std::size_t position = 0;
    while (position <= body.size()) {
        const std::size_t separator = body.find('\n', position);
        const std::size_t end = separator == std::string_view::npos ? body.size() : separator;
        const std::string_view trimmed = Trim(body.substr(position, end - position));
        if (!trimmed.empty() && !IsComment(trimmed)) {
            if (EqualsIgnoreCaseAscii(KeyOf(trimmed), key)) {
                return true;
            }
        }
        if (separator == std::string_view::npos) {
            break;
        }
        position = separator + 1;
    }
    return false;
}

bool ApplyAppendSetting(const std::wstring& path, const std::string& section, const std::string& key, bool has_value,
                        const std::string& value, SettingsResult& result, std::string& error) {
    result = SettingsResult::AlreadyPresent;
    if (!ValidateSection(section, error)) {
        return false;
    }
    if (!ValidateKey(key, error)) {
        return false;
    }
    if (!has_value) {
        error = "settings additions require an explicit string value; presence flags are not supported";
        return false;
    }
    for (const unsigned char c : value) {
        if (c < 32 || c == 127) {
            error = "settings value must not contain control characters";
            return false;
        }
    }
    std::string text;
    if (FileExists(path)) {
        try {
            text = ReadFileBytes(path);
        } catch (const std::exception& failure) {
            error = failure.what();
            return false;
        }
    }
    if (text.find('\0') != std::string::npos) {
        error = "config/launcher/settings.ini contains a NUL byte";
        return false;
    }
    if (SettingsContainsKey(text, section, key)) {
        return true;  // Preserve the existing line, value and formatting.
    }

    const std::string newline = NewlineFor(text);
    if (!text.empty() && text.back() != '\n') text += newline;
    text += ToLowerAscii(key) + "=" + value + newline;

    try {
        WriteFileBytesAtomic(path, text);
    } catch (const std::exception& failure) {
        error = failure.what();
        return false;
    }
    result = SettingsResult::Appended;
    return true;
}

}  // namespace updater
