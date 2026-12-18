#include "recording_sink.h"

#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <wrl/client.h>
#include <algorithm>
#include <bit>
#include <cstring>
#include <stdexcept>
#include <system_error>

namespace native_viewer {
namespace {
using Microsoft::WRL::ComPtr;
constexpr UINT32 fps = 30;
constexpr UINT32 sample_rate = 48000;
constexpr UINT32 stereo_bytes = 4;

void check(HRESULT result, const char* operation) {
    if (FAILED(result)) throw std::system_error(static_cast<int>(result), std::system_category(), operation);
}

// Keep the viewer usable on Windows editions without the Media Feature Pack.
struct MediaLibrary {
    HMODULE handle;
    explicit MediaLibrary(const wchar_t* name) : handle(LoadLibraryExW(name, nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32)) {
        if (!handle) throw std::runtime_error("Recording needs Windows Media Foundation. On Windows N, install the Media Feature Pack.");
    }
    ~MediaLibrary() { FreeLibrary(handle); }

    template<typename Function> Function entry(const char* name) const {
        auto address = GetProcAddress(handle, name);
        if (!address) throw std::runtime_error(std::string("Windows Media Foundation is missing ") + name);
        return std::bit_cast<Function>(address);
    }
};

struct MediaRuntime {
    MediaLibrary platform{L"mfplat.dll"}, read_write{L"mfreadwrite.dll"};
    const decltype(&MFShutdown) shutdown = platform.entry<decltype(&MFShutdown)>("MFShutdown");
    const decltype(&MFCreateMemoryBuffer) make_buffer = platform.entry<decltype(&MFCreateMemoryBuffer)>("MFCreateMemoryBuffer");
    const decltype(&MFCreateSample) make_sample = platform.entry<decltype(&MFCreateSample)>("MFCreateSample");
    const decltype(&MFCreateMediaType) make_type = platform.entry<decltype(&MFCreateMediaType)>("MFCreateMediaType");
    const HRESULT com = CoInitializeEx(nullptr, COINIT_MULTITHREADED);

    MediaRuntime() {
        if (com != RPC_E_CHANGED_MODE) check(com, "Initialize COM for recording");
        try {
            check(platform.entry<decltype(&MFStartup)>("MFStartup")(MF_VERSION, MFSTARTUP_FULL),
                  "Start Windows Media Foundation");
        } catch (...) {
            if (SUCCEEDED(com)) CoUninitialize();
            throw;
        }
    }
    ~MediaRuntime() {
        shutdown();
        if (SUCCEEDED(com)) CoUninitialize();
    }
};

struct PartialFile {
    std::filesystem::path path;
    bool created{};
    ~PartialFile() {
        if (created) DeleteFileW(path.c_str());
    }
};

// Compute both boundaries from the frame index. Rounding each duration
// independently would steadily separate the video and 48 kHz sample clocks.
constexpr LONGLONG timestamp(LONGLONG frame) { return frame * 10'000'000 / fps; }
}

struct RecordingSink::Impl {
    MediaRuntime media;
    std::filesystem::path output;
    PartialFile partial;
    ComPtr<IMFByteStream> file;
    ComPtr<IMFSinkWriter> writer;
    UINT32 width, height;
    DWORD video{}, audio{};
    LONGLONG frames{};

    Impl(const std::filesystem::path& destination, unsigned w, unsigned h)
        : output(destination), width(w), height(h) {
        if (w < 2 || h < 2 || w > 8192 || h > 8192 || (w | h) % 2)
            throw std::invalid_argument("MP4 recording requires even dimensions up to 8192 pixels");
        if (!output.is_absolute() || _wcsicmp(output.extension().c_str(), L".mp4") != 0 ||
            std::filesystem::exists(output))
            throw std::invalid_argument("Choose an absolute path for a new .mp4 file");

        GUID id{};
        check(CoCreateGuid(&id), "Create temporary recording name");
        wchar_t name[40]{};
        if (!StringFromGUID2(id, name, 40)) throw std::runtime_error("Cannot name temporary recording");
        partial.path = output.parent_path() / (std::wstring(name) + L".partial.mp4");
        auto create_file = media.platform.entry<decltype(&MFCreateFile)>("MFCreateFile");
        check(create_file(MF_ACCESSMODE_READWRITE, MF_OPENMODE_FAIL_IF_EXIST, MF_FILEFLAGS_NONE,
                          partial.path.c_str(), &file), "Create temporary MP4 beside the destination");
        partial.created = true;

        ComPtr<IMFAttributes> options;
        check(media.platform.entry<decltype(&MFCreateAttributes)>("MFCreateAttributes")(&options, 2),
              "Create MP4 settings");
        check(options->SetUINT32(MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, TRUE), "Allow hardware encoding");
        check(options->SetGUID(MF_TRANSCODE_CONTAINERTYPE, MFTranscodeContainerType_MPEG4), "Select MP4 container");
        auto create_writer = media.read_write.entry<decltype(&MFCreateSinkWriterFromURL)>("MFCreateSinkWriterFromURL");
        check(create_writer(nullptr, file.Get(), options.Get(), &writer), "Create MP4 writer");
        check(writer->AddStream(video_type(true).Get(), &video), "Add H.264 stream");
        check(writer->AddStream(audio_type(true).Get(), &audio), "Add AAC stream");
        check(writer->SetInputMediaType(video, video_type(false).Get(), nullptr), "Configure H.264 video encoder");
        check(writer->SetInputMediaType(audio, audio_type(false).Get(), nullptr), "Configure stereo AAC encoder");
        check(writer->BeginWriting(), "Start MP4 recording");
    }

    ComPtr<IMFMediaType> video_type(bool encoded) const {
        ComPtr<IMFMediaType> type;
        check(media.make_type(&type), "Create video format");
        check(type->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video), "Select video");
        check(type->SetGUID(MF_MT_SUBTYPE, encoded ? MFVideoFormat_H264 : MFVideoFormat_RGB32), "Select video format");
        check(type->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive), "Set progressive video");
        check(MFSetAttributeSize(type.Get(), MF_MT_FRAME_SIZE, width, height), "Set video dimensions");
        check(MFSetAttributeRatio(type.Get(), MF_MT_FRAME_RATE, fps, 1), "Set video rate");
        check(MFSetAttributeRatio(type.Get(), MF_MT_PIXEL_ASPECT_RATIO, 1, 1), "Set square pixels");
        if (encoded) {
            const auto bitrate = std::clamp(width * height * 8u, 2'000'000u, 65'000'000u);
            check(type->SetUINT32(MF_MT_AVG_BITRATE, bitrate), "Set H.264 bit rate");
        } else {
            // Positive RGB stride identifies a top-down D3D frame.
            check(type->SetUINT32(MF_MT_DEFAULT_STRIDE, width * 4), "Set video row stride");
        }
        return type;
    }

    ComPtr<IMFMediaType> audio_type(bool encoded) const {
        ComPtr<IMFMediaType> type;
        check(media.make_type(&type), "Create audio format");
        check(type->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio), "Select audio");
        check(type->SetGUID(MF_MT_SUBTYPE, encoded ? MFAudioFormat_AAC : MFAudioFormat_PCM), "Select audio format");
        check(type->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, 2), "Set stereo audio");
        check(type->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, sample_rate), "Set audio sample rate");
        check(type->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16), "Set audio sample depth");
        check(type->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, encoded ? 24'000 : sample_rate * stereo_bytes),
              "Set audio bit rate");
        if (!encoded) check(type->SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, stereo_bytes), "Set PCM alignment");
        return type;
    }

    void write(DWORD stream, const void* data, DWORD size) {
        ComPtr<IMFMediaBuffer> buffer;
        check(media.make_buffer(size, &buffer), "Allocate recording buffer");
        BYTE* dest{};
        check(buffer->Lock(&dest, nullptr, nullptr), "Lock recording buffer");
        std::memcpy(dest, data, size);
        check(buffer->Unlock(), "Unlock recording buffer");
        check(buffer->SetCurrentLength(size), "Set recording buffer length");
        ComPtr<IMFSample> sample;
        check(media.make_sample(&sample), "Create recording sample");
        check(sample->AddBuffer(buffer.Get()), "Attach recording buffer");
        check(sample->SetSampleTime(timestamp(frames)), "Set recording timestamp");
        check(sample->SetSampleDuration(timestamp(frames + 1) - timestamp(frames)), "Set recording duration");
        check(writer->WriteSample(stream, sample.Get()), stream == video ? "Write video frame" : "Write scene audio");
    }
};

RecordingSink::RecordingSink(const std::filesystem::path& output, unsigned width, unsigned height)
    : impl_(std::make_unique<Impl>(output, width, height)) {}
RecordingSink::~RecordingSink() = default;

void RecordingSink::append(std::span<const std::uint32_t> bgra, std::span<const char> pcm) {
    auto& s = *impl_;
    if (!s.writer) throw std::logic_error("Recording already finished");
    if (bgra.size() != s.width * s.height || pcm.size() != sample_rate / fps * stereo_bytes)
        throw std::invalid_argument("Invalid image or stereo sample count for a 30 FPS recording frame");
    s.write(s.video, bgra.data(), static_cast<DWORD>(bgra.size_bytes()));
    s.write(s.audio, pcm.data(), static_cast<DWORD>(pcm.size()));
    ++s.frames;
}

void RecordingSink::finish() {
    auto& s = *impl_;
    if (!s.writer) throw std::logic_error("Recording already finished");
    if (!s.frames) throw std::runtime_error("Recording has no frames");
    check(s.writer->Finalize(), "Finalize MP4 recording");
    s.writer.Reset();
    s.file.Reset();
    // Both paths share a directory. MoveFileW never replaces an existing file,
    // even if another application created it while the take was in progress.
    if (!MoveFileW(s.partial.path.c_str(), s.output.c_str()))
        throw std::system_error(GetLastError(), std::system_category(), "Publish new recording");
    s.partial.created = false;
}
}
