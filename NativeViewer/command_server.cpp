#include "command_server.h"
#include <windows.h>
#include <algorithm>
#include <atomic>
#include <chrono>
#include <condition_variable>
#include <deque>
#include <mutex>
#include <stdexcept>
#include <thread>

namespace native_viewer {
struct CommandServer::Impl {
    HANDLE input{GetStdHandle(STD_INPUT_HANDLE)}, output{GetStdHandle(STD_OUTPUT_HANDLE)};
    std::string input_buffer;
    std::mutex mutex;
    std::condition_variable wake;
    std::deque<std::string> outgoing;
    std::size_t queued_bytes{};
    std::atomic<bool> disconnected{}, output_failed{}, stop{};
    bool discarding{}, writing{}, input_closed{};
    std::thread writer;
};
CommandServer::CommandServer():impl_(std::make_unique<Impl>()) {
    auto& s=*impl_;
    if(GetFileType(s.input)!=FILE_TYPE_PIPE || GetFileType(s.output)!=FILE_TYPE_PIPE)
        throw std::runtime_error("--stdio requires redirected stdin and stdout pipes.");
    s.writer=std::thread([this]{
        auto& s=*impl_;
        for(;;){
            std::string line;
            {
                std::unique_lock lock(s.mutex);
                s.wake.wait(lock,[&]{return s.stop || !s.outgoing.empty();});
                if(s.stop)break;
                line=std::move(s.outgoing.front());s.outgoing.pop_front();
                s.queued_bytes-=line.size();s.writing=true;
            }
            std::size_t offset=0;
            while(offset<line.size() && !s.stop){
                DWORD written=0;
                if(!WriteFile(s.output,line.data()+offset,static_cast<DWORD>(line.size()-offset),&written,nullptr) || !written){
                    s.disconnected=true;s.output_failed=true;break;
                }
                offset+=written;
            }
            { std::lock_guard lock(s.mutex);s.writing=false; }
            s.wake.notify_all();
            if(s.output_failed)break;
        }
    });
}
CommandServer::~CommandServer(){
    auto& s=*impl_;s.stop=true;s.wake.notify_all();
    if(s.writer.joinable()){
        CancelSynchronousIo(s.writer.native_handle());
        // Closing the inherited write handle also interrupts an outstanding
        // write on Wine implementations without CancelSynchronousIo support.
        CloseHandle(s.output);
        s.writer.join();
    }
}
void CommandServer::send(std::string json){
    auto& s=*impl_;json+='\n';
    std::lock_guard lock(s.mutex);
    // getState can carry 50,000 tree positions alongside the full rail network.
    if(s.outgoing.size()>=128 || s.queued_bytes+json.size()>32*1024*1024){s.disconnected=true;return;}
    s.queued_bytes+=json.size();s.outgoing.push_back(std::move(json));s.wake.notify_one();
}
std::vector<std::string> CommandServer::poll(){
    auto& s=*impl_;
    // Bounded native geometry submissions can exceed the original control-only
    // 64 KiB allowance. The managed client enforces the same UTF-8 byte limit.
    constexpr std::size_t limit=4*1024*1024;
    DWORD available=0;
    if(!s.input_closed && !PeekNamedPipe(s.input,nullptr,0,nullptr,&available,nullptr))s.input_closed=true;
    if(available && s.input_buffer.size()<=limit){
        char data[16384];DWORD read=0;
        const auto capacity=static_cast<DWORD>(limit+1-s.input_buffer.size());
        if(!ReadFile(s.input,data,std::min<DWORD>({available,sizeof(data),capacity}),&read,nullptr) || !read)s.input_closed=true;
        else s.input_buffer.append(data,read);
    }
    std::vector<std::string> lines;
    while(lines.size()<32){
        auto end=s.input_buffer.find('\n');
        if(end==std::string::npos){
            if(s.input_buffer.size()>limit){
                if(!s.discarding)send("{\"id\":null,\"ok\":false,\"error\":\"Command exceeds 4194304 bytes\"}");
                s.discarding=true;s.input_buffer.clear();
            }
            break;
        }
        if(s.discarding){s.input_buffer.erase(0,end+1);s.discarding=false;continue;}
        if(end>limit){send("{\"id\":null,\"ok\":false,\"error\":\"Command exceeds 4194304 bytes\"}");s.input_buffer.erase(0,end+1);continue;}
        auto line=s.input_buffer.substr(0,end);s.input_buffer.erase(0,end+1);
        if(!line.empty() && line.back()=='\r')line.pop_back();
        if(!line.empty())lines.push_back(std::move(line));
    }
    if(s.input_closed && s.input_buffer.find('\n')==std::string::npos){
        if(!s.input_buffer.empty() && !s.discarding)send("{\"id\":null,\"ok\":false,\"error\":\"Incomplete command at EOF\"}");
        s.input_buffer.clear();s.disconnected=true;
    }
    return lines;
}
bool CommandServer::disconnected()const{return impl_->disconnected;}
void CommandServer::flush(){
    auto& s=*impl_;std::unique_lock lock(s.mutex);
    s.wake.wait_for(lock,std::chrono::milliseconds(500),[&]{return (s.outgoing.empty()&&!s.writing)||s.output_failed;});
}
}
