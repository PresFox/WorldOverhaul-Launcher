// Included after the directive reader. A profile is atomic: malformed files
// leave their family at the documented all-off defaults.
void LoadFamilyProfiles(const RegistryBuildPaths& paths,
    std::span<FamilyProfileValues> output, std::vector<RegistryIssue>& issues) {
    static constexpr std::array<std::wstring_view, 17> roots{
        L"roads", L"road_bridges", L"rails", L"rail_bridges", L"footpaths",
        L"electricity", L"pipes", L"heating", L"fences", L"foot_bridges",
        L"road_tunnels", L"factory_connections", L"conveyors", L"industrial_pipes",
        L"cableways", L"airports", L"foot_tunnels"};
    for (const auto root : roots) {
        const auto domain = DomainFromRelative(fs::path(root));
        if (!domain || static_cast<std::size_t>(*domain) >= output.size()) continue;
        const auto file = paths.configRoot / root / L"profiles/family.ini";
        std::error_code error;
        if (!fs::exists(file, error)) {
            if (error) Issue(issues, file, 0, L"family profile cannot be inspected");
            continue;
        }
        const auto parsed = ParseDirectiveFile(file, issues);
        if (!parsed) continue;
        FamilyProfileValues candidate;
        bool valid = true;
        std::unordered_set<std::wstring> seen;
        for (const auto& directive : parsed->directives) {
            float* target{};
            float maximum = (std::numeric_limits<float>::max)();
            if (directive.token == L"SNAP_RELATIVE_ANGLE_STEP") {
                target = &candidate.relativeAngleStepDegrees;
                maximum = 180.0f;
            } else if (directive.token == L"SNAP_GRID_ANGLE_STEP") {
                target = &candidate.gridAngleStepDegrees;
                maximum = 360.0f;
            } else if (directive.token == L"SNAP_LENGTH_STEP") {
                target = &candidate.lengthStepMeters;
            } else if (directive.token == L"SNAP_RADIUS_STEP") {
                target = &candidate.radiusStepMeters;
            } else if (directive.token == L"PARALLEL_SPACING") {
                target = &candidate.parallelSpacingMeters;
            }
            const auto value = directive.arguments.size() == 1
                ? ParseFloat(directive.arguments.front()) : std::nullopt;
            if (!target || !seen.insert(directive.token).second || !value ||
                *value < 0.0f || *value > maximum) {
                Issue(issues, file, directive.line, L"$" + directive.token +
                    L" must be a known singleton with one finite nonnegative value within its range; family profile rejected");
                valid = false;
                continue;
            }
            *target = *value;
        }
        if (valid) output[static_cast<std::size_t>(*domain)] = candidate;
    }
}
