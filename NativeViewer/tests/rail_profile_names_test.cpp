#include "registry/tests/registry_test_fixture.h"

#include <algorithm>
#include <cmath>
#include <iostream>
#include <stdexcept>
#include <string>
#include <vector>

namespace {
namespace reg = wo_infrastructure::registry;
using reg::testing::RegistryFixture;

void require(bool value, const char* message) {
    if (!value) throw std::runtime_error(message);
}

std::string profile(std::string_view id, std::string_view nameDirective) {
    return "$RAIL_CLASS_PROFILE " + std::string(id) + "\n" + std::string(nameDirective) +
        "$GAUGE 1.435\n$TRACK_WIDTH 3.2\n$MINIMUM_RADIUS 47\n$MAXIMUM_GRADE 7\n"
        "$VEHICLE_GROUP CONVENTIONAL SPECIAL_TRAINS\n$SERVICE_GROUP RAIL_SERVICE MAINTENANCE\n"
        "$PLACEMENT_MODE STANDARD\n$REQUIRED_PHASE SOVIET_CONSTRUCTION_RAILWAY_LAYING\n"
        "$REQUIRED_PHASE SOVIET_CONSTRUCTION_GROUNDWORKS\n$COMPATIBLE_CONNECTION RAIL\n"
        "$MIN_BRIDGE_HEIGHT 3.25\n$BRIDGE_MINIMUM_RADIUS 55\n$BRIDGE_MAXIMUM_GRADE 4\n"
        "$FORM_SUPPORT SURFACE BRIDGE TUNNEL\n$ALLOW_SPLIT_AND_MERGE 1\n"
        "$CONSTRUCTION_WITHOUT_TRACK_BUILDER 0\n$BRIDGE_CAN_CROSS_BUILDINGS 1\n"
        "$BALLAST_HEIGHT 0.3\n$BALLAST_EDGE_HEIGHT 0.1\n$SLEEPER_HEIGHT 0.28\n"
        "$RAIL_BASE_HEIGHT 0.31\n$RAIL_PROFILE_HEIGHT 0.13\n$RAIL_PROFILE_HALF_WIDTH 0.06\n" +
        RegistryFixture::RailClassAssets() + "$RAIL_CLASS_PROFILE_ADD\n";
}

reg::RegistryBuildResult build(const RegistryFixture& fixture, std::string_view text) {
    fixture.Write("config/rails/profiles/rail_classes.ini", text);
    auto loader = reg::testing::FixtureAssetLoader();
    auto catalogue = reg::BuildCatalogueAssetRegistry(fixture.Paths(), loader, 1);
    require(catalogue.registry != nullptr, "Synthetic catalogue failed");
    // Exercise the public offline reader and publication/indexing path. A name
    // accepted by token parsing must still survive class binding and indexing.
    return reg::BuildInfrastructureRegistry(fixture.Paths(), false, &loader, catalogue.registry);
}

void check_operational_settings(const reg::RailClassDefinition& value) {
    const auto close_enough = [](float a, float b) { return std::abs(a - b) < 0.00001f; };
    require(close_enough(value.gaugeMeters, 1.435f) && close_enough(value.trackWidthMeters, 3.2f) &&
        close_enough(value.minimumCurveRadiusMeters, 47) && close_enough(value.maximumSlopePercent, 7),
        "Display name altered operational geometry");
    require(value.vehicleGroups == std::vector<std::wstring>{L"CONVENTIONAL", L"SPECIAL_TRAINS"} &&
        value.serviceGroups == std::vector<std::wstring>{L"RAIL_SERVICE", L"MAINTENANCE"},
        "Display name altered multi-value vehicle/service compatibility");
    require(value.requiredPhases == std::vector<std::wstring>{L"SOVIET_CONSTRUCTION_RAILWAY_LAYING", L"SOVIET_CONSTRUCTION_GROUNDWORKS"} &&
        value.compatibleConnections == std::vector<std::wstring>{L"RAIL"},
        "Display name altered phase or connection requirements");
    require(value.formSupport == std::vector<reg::RailForm>{reg::RailForm::Surface, reg::RailForm::Bridge, reg::RailForm::Tunnel} &&
        value.placementMode == reg::RailPlacementMode::Standard && value.allowSplitAndMerge &&
        !value.constructionWithoutTrackBuilder && value.bridgeCanCrossBuildings,
        "Display name altered form or construction flags");
    require(close_enough(value.minBridgeHeight, 3.25f) && value.bridgeMinimumCurveRadiusMeters == 55 &&
        value.bridgeMaximumSlopePercent == 4 && close_enough(value.ballastHeightMeters, .3f) &&
        close_enough(value.ballastEdgeHeightMeters, .1f) && close_enough(value.sleeperHeightMeters, .28f) &&
        close_enough(value.railBaseHeightMeters, .31f) && close_enough(value.railProfileHeightMeters, .13f) &&
        close_enough(value.railProfileHalfWidthMeters, .06f), "Display name altered class heights or bridge limits");
    require(value.assetSelectors.at(L"CATANARY_SET") == L"rail_catenary_fixture_pole_3" &&
        value.assetSelectors.at(L"SLEEPER_MODEL") == L"sleepers_fixture_sleeper_3" &&
        value.sleeperDistanceMeters && close_enough(*value.sleeperDistanceMeters, .8f) &&
        !value.catalogueBindings.empty(), "Named class lost its catalogue asset selections/bindings");
}

void valid_names_and_legacy() {
    RegistryFixture fixture;
    const auto text = profile("CONVENTIONAL_WOOD", "$NAME \"  Conventional Wood  \"\n") +
        profile("CONVENTIONAL_CONCRETE", "$NAME \"Conventional Wood\"\n") +
        profile("UNICODE", "$NAME \"Voie étroite\"\n") + profile("LEGACY", "");
    auto result = build(fixture, text);
    require(result.registry && result.registry->RailClasses().size() == 4,
        "Distinct IDs with shared display names were lost or collapsed");
    const auto* wood = result.registry->FindRailClass(L"CONVENTIONAL_WOOD");
    const auto* concrete = result.registry->FindRailClass(L"CONVENTIONAL_CONCRETE");
    const auto* unicode = result.registry->FindRailClass(L"UNICODE");
    const auto* legacy = result.registry->FindRailClass(L"LEGACY");
    require(wood && concrete && unicode && legacy && wood != concrete,
        "Display names replaced stable class identity/indexing");
    require(wood->displayName == L"Conventional Wood" && concrete->displayName == wood->displayName,
        "Quoted display name was not trimmed/preserved");
    require(unicode->displayName == L"Voie étroite", "UTF-8 display name did not survive parsing");
    require(legacy->displayName.empty(), "Legacy class fabricated a display name");
    require(result.registry->FindRailClass(L"Conventional Wood") == nullptr,
        "Display name was incorrectly registered as a class identity");
    for (const auto& value : result.registry->RailClasses()) check_operational_settings(value);
    const auto profilePath = fixture.root / "config/rails/profiles/rail_classes.ini";
    require(std::none_of(result.issues.begin(), result.issues.end(), [&](const auto& issue) {
        return issue.file == profilePath && issue.severity == reg::RegistryIssueSeverity::Error;
    }), "Valid named or legacy profiles produced errors");
    require(!result.stateWritten && result.identitiesAdded == 0,
        "Reading display labels allocated/wrote persistent identity state");
}

void invalid_names_reject_only_their_block() {
    const std::vector<std::string> malformed{
        "$NAME\n", "$NAME \"\"\n", "$NAME \"  \t  \"\n", "$NAME First Second\n",
        "$NAME \"First\" \"Second\"\n", "$NAME \"First\"\n$NAME \"Second\"\n",
        "$NAME \"First\"\n$NAME \"First\"\n", "$NAME # missing label\n",
        "$NAME \"\" ; empty label\n", "$NAME \"First\" \"Second\" // two values\n",
        "$NAME \"First\" # first\n$NAME \"First\" // duplicate\n"
    };
    for (const auto& name : malformed) {
        RegistryFixture fixture;
        const auto result = build(fixture, profile("INVALID", name) + profile("VALID_AFTER", "$NAME After\n"));
        require(result.registry && result.registry->FindRailClass(L"INVALID") == nullptr,
            "Malformed/duplicate NAME was accepted");
        const auto* valid = result.registry->FindRailClass(L"VALID_AFTER");
        require(valid && valid->displayName == L"After" && result.registry->RailClasses().size() == 1,
            "Invalid label prevented recovery at the next class block");
        check_operational_settings(*valid);
        const auto profilePath = fixture.root / "config/rails/profiles/rail_classes.ini";
        require(std::any_of(result.issues.begin(), result.issues.end(), [&](const auto& issue) {
            return issue.file == profilePath && issue.line > 0 &&
                issue.severity == reg::RegistryIssueSeverity::Error && issue.message.find(L"NAME") != std::wstring::npos;
        }), "Rejected name did not identify the profile file/line/token");
    }
}

void name_comments_are_quote_aware_and_scoped() {
    RegistryFixture fixture;
    std::string text;
    for (const auto* suffix : {"# trailing note", "; trailing note", "// trailing note with an unmatched \""}) {
        const auto id = "COMMENT_" + std::to_string(text.size());
        text += profile(id, "$NAME \"Shared network\" " + std::string(suffix) + "\n");
    }
    text += profile("LITERALS", "$NAME \"  Hash # semicolon ; slash // and / literal  \" # comment\n");
    text += profile("UNQUOTED", "$name Standard// adjacent comment\n");
    text += profile("SINGLE_SLASH", "$NAME A/B; adjacent comment\n");
    auto result = build(fixture, text);
    require(result.registry && result.registry->RailClasses().size() == 6,
        "Commented labels were rejected or collapsed");
    for (const auto& value : result.registry->RailClasses()) {
        check_operational_settings(value);
        if (value.internalName.starts_with(L"COMMENT_"))
            require(value.displayName == L"Shared network", "Inline comment became part of the label");
    }
    require(result.registry->FindRailClass(L"LITERALS")->displayName == L"Hash # semicolon ; slash // and / literal",
        "Quoted comment characters were removed from the label");
    require(result.registry->FindRailClass(L"UNQUOTED")->displayName == L"Standard" &&
        result.registry->FindRailClass(L"SINGLE_SLASH")->displayName == L"A/B",
        "Unquoted adjacent comments or literal single slash differ from managed settings");

    auto otherDirective = profile("OTHER_TOKEN", "$NAME \"Valid\" # label note\n");
    const auto gauge = otherDirective.find("$GAUGE 1.435\n");
    require(gauge != std::string::npos, "Gauge fixture absent");
    otherDirective.replace(gauge, std::string("$GAUGE 1.435\n").size(), "$GAUGE 1.435 # still invalid here\n");
    result = build(fixture, otherDirective + profile("VALID_AFTER", "$NAME After\n"));
    require(result.registry && !result.registry->FindRailClass(L"OTHER_TOKEN") &&
        result.registry->FindRailClass(L"VALID_AFTER"), "NAME comment handling changed another token's grammar");
}
} // namespace

int main() {
    try {
        valid_names_and_legacy();
        invalid_names_reject_only_their_block();
        name_comments_are_quote_aware_and_scoped();
        std::cout << "PASS: rail profile names, stable IDs, legacy compatibility and malformed-name recovery\n";
        return 0;
    } catch (const std::exception& error) {
        std::cerr << "FAIL: " << error.what() << '\n';
        return 1;
    }
}
