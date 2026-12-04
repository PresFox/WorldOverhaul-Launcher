#include <cstdio>
#include <string>

#include "updater.h"

namespace {

const char* kUsage =
    "usage: worldoverhaul_updater.exe --package <staged folder> --install-root <WorldOverhaul folder>\n"
    "       --parent-pid <id> --parent-start-ticks <utc ticks> --manifest-sha256 <digest>\n"
    "       --branch <stable|beta> --version <x.y.z> --ready-file <handshake file>\n";

}  // namespace

int wmain(int argc, wchar_t** argv) {
    updater::Options options;
    bool parsed = false;
    std::string error;
    const int parse_result = updater::ParseOptions(argc, argv, options, parsed, error);
    if (!parsed) {
        std::fprintf(stderr, "worldoverhaul_updater: %s\n", error.c_str());
        std::fputs(kUsage, stderr);
        return parse_result;
    }
    if (options.self_test) {
        const int failures = updater::RunSelfTests();
        std::printf("worldoverhaul_updater self-test: %d check(s), %d failure(s)\n",
                updater::SelfTestCheckCount(), failures);
        return failures == 0 ? updater::kExitSuccess : updater::kExitSelfTestFailed;
    }
    return updater::Run(options);
}
