#pragma once

// Append-only text log for the updater. Logs are retained on every outcome,
// including failures and interrupted transactions, because they are the only
// evidence a launcher or the user has after the updater exits.

#include <string>
#include <string_view>

#include "util.h"

namespace updater {

class Logger final {
public:
    ~Logger();

    // Prefers `path`; falls back to the temporary directory when the install
    // root cannot be written. Never throws.
    void Open(const std::wstring& path);
    void OpenFallback(std::wstring_view base_name);

    void Info(std::string_view message);
    void Warn(std::string_view message);
    void Error(std::string_view message);
    void Trace(std::string_view message);

    bool opened() const { return file_.get() != nullptr; }
    const std::wstring& path() const { return path_; }

private:
    void Write(const char* level, std::string_view message);

    std::wstring path_;
    UniqueHandle file_;
};

}  // namespace updater
