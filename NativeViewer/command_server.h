#pragma once
#include <memory>
#include <string>
#include <vector>

namespace native_viewer {
// Bounded JSON-lines transport. Only the render thread executes commands;
// the writer thread prevents a non-reading parent from blocking rendering.
class CommandServer {
public:
    CommandServer();
    ~CommandServer();
    CommandServer(const CommandServer&) = delete;
    CommandServer& operator=(const CommandServer&) = delete;
    std::vector<std::string> poll();
    void send(std::string json);
    bool disconnected() const;
    void flush();
private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
