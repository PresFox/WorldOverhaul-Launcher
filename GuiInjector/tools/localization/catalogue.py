"""Build the additive English resource inventory; never rewrite runtime UI code.

Input is Roslyn syntax output from extract.ps1, not a regex scan of C# source.
Classification is intentionally conservative: plausible displayed prose remains
in the English catalogue, while every excluded expression stays in the audit.
Review decisions can be pinned in overrides.json by source path + expression.
"""
from __future__ import annotations

import argparse
import collections
import hashlib
import json
import re
import xml.etree.ElementTree as ET
from pathlib import Path

UI_PROPERTIES = {"Text", "Content", "Header", "Title", "Watermark", "PlaceholderText", "Tip", "ToolTip"}
INTERNAL_PROPERTIES = {"Name", "Tag", "Classes", "Selector", "CommandParameter", "AutomationId", "Property", "FormatString", "StringFormat", "ColumnDefinitions", "RowDefinitions", "FontFamily"}
UI_METHODS = {
    "Text", "Label", "Heading", "Section", "Field", "Card", "Fact", "Button", "ActionButton", "AsyncButton", "IconButton",
    "Toggle", "AccessToggle", "Check", "Checkbox", "Radio", "Choice", "AddChoice", "AddOption", "AddField", "AddRow", "Row",
    "AddText", "AddBool", "AddBoolean", "AddNumber", "AddEnum", "AddString", "AddFlag", "Info", "Help", "Hint", "Tooltip",
    "ShowError", "ShowMessage", "ShowWarning", "Message", "Confirm", "ConfirmAsync", "Notice", "Notify", "SetStatus", "Status",
    "SetTip", "SetName", "SetHelpText", "SetValue", "SetCurrentValue", "Report", "Error", "Fail", "Warn", "Ask", "AskAsync",
}
INTERNAL_METHODS = {
    "Parse", "TryParse", "Match", "Matches", "IsMatch", "Replace", "Split", "StartsWith", "EndsWith", "Contains", "Equals",
    "Get", "GetValueOrDefault", "TryGetValue", "GetProperty", "TryGetProperty", "Set", "Remove", "Within", "Combine", "JoinPath",
    "GetEnvironmentVariable", "GetManifestResourceStream", "GetMethod", "GetField", "GetProperty", "FindControl", "Find",
}
COMMON = {
    "Save": "Common.Save", "Cancel": "Common.Cancel", "OK": "Common.OK", "Yes": "Common.Yes", "No": "Common.No",
    "Close": "Common.Close", "Apply": "Common.Apply", "Edit": "Common.Edit", "Delete": "Common.Delete", "Remove": "Common.Remove",
    "Create new": "Common.CreateNew", "None": "Common.None", "Default": "Common.Default", "Browse": "Common.Browse",
    "Browse…": "Common.BrowseEllipsis", "Back": "Common.Back", "Next": "Common.Next", "Previous": "Common.Previous",
    "Reset": "Common.Reset", "Retry": "Common.Retry", "Name": "Common.Name", "Description": "Common.Description",
}


def classify(record: dict) -> tuple[str, str]:
    value = record["value"]
    if not isinstance(value, str):
        return "excluded", "non-text compiler value"
    if re.search(r"[\x00-\x08\x0b\x0c\x0e-\x1f]", value):
        return "excluded", "binary/control-byte protocol text, not an XML/UI string"
    trimmed = value.strip()
    contexts = record["contexts"]
    if not trimmed or not re.search(r"[A-Za-z]", trimmed):
        return "excluded", "empty, punctuation, numeric, or pictographic text"
    if contexts and contexts[0]["kind"] == "NavigationLabel":
        return "navigation", "distribution navigation label (source may be hidden by current menu policy)"
    if contexts and contexts[0]["kind"] == "XamlAttribute":
        attribute = contexts[0]["detail"]
        if attribute in INTERNAL_PROPERTIES or trimmed.startswith("{"):
            return "excluded", "XAML identifier, style selector or binding"
        return "ui", "literal XAML UI property"
    for c in contexts:
        if c["kind"] in {"ConstantPatternSyntax", "CaseSwitchLabelSyntax", "AttributeArgumentSyntax", "AttributeSyntax"}:
            return "excluded", "code pattern or attribute metadata"
        if c["kind"] == "AssignmentExpressionSyntax":
            prop = c["detail"].split(".")[-1]
            if prop in INTERNAL_PROPERTIES and not (prop == "Name" and " " in trimmed):
                return "excluded", "control identity, style, format or command metadata"
            if prop in UI_PROPERTIES and not re.match(r"(?i)(?:draft|source|definition|template|document|model)\.", c["detail"]):
                return "ui", "displayed property assignment"
            break
    calls = [c["detail"] for c in contexts if c["kind"] == "InvocationExpressionSyntax"]
    named_text = next((c["detail"] for c in contexts if c["kind"] in {"VariableDeclaratorSyntax", "AssignmentExpressionSyntax"}), "").split(".")[-1].lower()
    if named_text in {"noun", "itemnoun", "label", "labels", "caption", "title", "prompt", "description", "tooltip", "help"}:
        return "ui", "named UI caption/noun/description value"
    argument_index = next((c["detail"] for c in contexts if c["kind"] == "ArgumentSyntax"), "")
    if calls and ((calls[0].endswith("ChooseEditAsync") and argument_index == "1") or
                  (calls[0].endswith(("CreateDraftAsync", "EditDraftAsync")) and argument_index == "3")):
        return "ui", "catalogue dialog item noun"
    creation = next((c["detail"] for c in contexts if c["kind"] == "ObjectCreationExpressionSyntax"), "")
    if creation == "NewContentDialog" and argument_index == "0":
        return "ui", "new-content dialog item noun"
    first_creation = next((i for i,c in enumerate(contexts) if c["kind"] == "ObjectCreationExpressionSyntax"), 999)
    first_call = next((i for i,c in enumerate(contexts) if c["kind"] == "InvocationExpressionSyntax"), 999)
    if creation.endswith(("Exception", "Error")) and first_creation < first_call:
        return "error", "exception message potentially surfaced by the launcher"
    if calls:
        nearest = calls[0]
        method = nearest.split(".")[-1]
        if re.search(r"(?i)(?:^|\.)(?:log|logger|console)(?:\.|$)", nearest) or re.search(r"(?:WriteLog|LogMessage|WriteException|Debug|Trace)$", method):
            return "excluded", "log/console-only diagnostic"
        if re.search(r"(?:\.Classes\.|\.SetClass$)", nearest):
            return "excluded", "UI style-class identity"
        if nearest.startswith(("Brush.", "Geometry.", "StreamGeometry.", "Color.", "Regex.", "Path.", "File.", "Directory.", "Encoding.", "JsonSerializer.")):
            return "excluded", "colour, geometry, regex, filesystem or serialization literal"
    if creation.endswith(("Exception", "Error")):
        # Exceptions are frequently caught into status.Text / error dialogs.
        return "error", "exception message potentially surfaced by the launcher"
    if re.fullmatch(r"#[0-9a-fA-F]{3,8}|(?:[0-9A-Fa-f]{2}){16,}|[0-9]+(?:\.[0-9]+)+", trimmed):
        return "excluded", "colour/hash/version"
    if re.fullmatch(r"(?:Auto|\*|[\d.]+\*?)(?:,(?:Auto|\*|[\d.]+\*?))*", trimmed):
        return "excluded", "grid track sizes"
    if re.match(r"^(?:https?|avares|file)://|^--[a-z]|^\$[A-Z_]+|^\[\w+\]$", trimmed):
        return "excluded", "URL, command-line option or definition token"
    if re.fullmatch(r"[^\s]+\.(?:ini|json|png|jpg|jpeg|dds|mtl|nmf|dll|exe|pdb|txt|md|state|zip|py|ps1|cs|resx|xml|html|obj|fbx|bmp|tga|gif|webp|ttf|otf|tmp|bak|log)", trimmed, re.I):
        return "excluded", "filename or asset pattern"
    if re.match(r"^(?:\{\d+\})*\$[A-Z_]+|^# |^\w+/\{\d+\}|^[\w/-]+/\{\d+\}|^\{\d+\}\?\w+=|^tcp:port=", trimmed):
        return "excluded", "generated token, path or query template"
    without_arguments = re.sub(r"\{\d+(?:[^}]*)\}", "", trimmed).strip()
    if re.fullmatch(r"\$[A-Z_]+", without_arguments) or re.fullmatch(r"[a-z]+[-_][{}0-9]+", trimmed):
        return "excluded", "generated token or identity template"
    if re.search(r"\\[dwsbSDW]|\(\?[<:=!ims]|\^\[|\[\^|\$[A-Z_]+.*[\r\n]|^M[0-9].*\b[HLVZ]", trimmed):
        return "excluded", "regex, generated definition text or vector path"
    if record.get("nestedInterpolation") and contexts and contexts[0]["kind"] == "ConditionalExpressionSyntax":
        return "ui", "displayed conditional branch within an interpolated message"
    if re.fullmatch(r"[a-z][A-Za-z0-9]*[A-Z][A-Za-z0-9]*|[A-Za-z]+_[A-Z0-9_]+", trimmed):
        return "excluded", "camelCase control/property identity or prefixed token"
    if re.fullmatch(r"(?:[A-Z][a-z0-9]+){2,}\d*", trimmed) and trimmed not in COMMON:
        return "excluded", "PascalCase control or type identifier"
    if calls:
        nearest = calls[0]
        method = nearest.split(".")[-1]
        if method in UI_METHODS or re.search(r"(?:Button|Label|Field|Section|Message|Dialog|Tooltip|Warning|Error|Notice|Heading)$", method):
            # Identifiers passed to helpers are separate from their captions.
            if re.fullmatch(r"[a-z_][a-z0-9_.-]*|[A-Z][A-Z0-9_]+", trimmed) and trimmed not in {"OK", "ON", "OFF", "USD", "RUB", "PNG", "OBJ", "NMF", "DDS", "MTL", "FPS", "WASD", "RGB", "RGBA"}:
                return "excluded", "helper parameter is an internal identifier/token"
            return "ui", "UI helper or notification argument"
        if method in INTERNAL_METHODS and re.fullmatch(r"[\w$./\\: -]+", trimmed) and " " not in trimmed:
            return "excluded", "lookup, comparison or parser key"
    if any(c["kind"] == "BinaryExpressionSyntax" for c in contexts):
        # Whole '+' concatenations have already been folded into one template.
        if len(trimmed.split()) < 2:
            return "excluded", "comparison/key literal"
    if re.fullmatch(r"[A-Z][A-Z0-9_]*", trimmed) and trimmed not in {"OK", "ON", "OFF", "USD", "RUB", "PNG", "OBJ", "NMF", "DDS", "MTL", "FPS", "WASD", "RGB", "RGBA", "PLAY"}:
        return "excluded", "definition/enum/protocol token"
    if re.fullmatch(r"[a-z][a-z0-9_.:/\\-]*", trimmed) and trimmed not in {"workers", "workdays", "resources", "per metre", "automatic"}:
        return "excluded", "lowercase identity, path or protocol value"
    if re.search(r"\b(?:SELECT|INSERT|UPDATE|CREATE TABLE|Content-Type|application/json|GET|POST)\b|^[a-zA-Z]:[\\/]|^\w+=", trimmed):
        return "excluded", "protocol/header/code text"
    if re.search(r"[A-Za-z]{2}", trimmed):
        return "candidate", "human-readable fallback; review before wiring resources"
    return "excluded", "non-language literal"


def slug(value: str) -> str:
    value = re.sub(r"\{\d+(?:[^}]*)\}", " ", value)
    words = re.findall(r"[A-Za-z0-9]+", value)
    return "".join(w[:1].upper() + w[1:] for w in words[:9])[:100] or "Message"


def source_id(record: dict) -> str:
    return record["path"] + "\n" + record["expression"]


def derived_field_labels(raw: dict) -> list[dict]:
    # These tokens are not translated. The current editor humanizes their names
    # into captions; catalogue the resulting English as well as explicit labels.
    special = {
        "BRIDGE_MAXIMUM_GRADE": "Maximum slope (%)", "BRIDGE_MINIMUM_RADIUS": "Minimum turn radius (m)",
        "MAX_SPEED": "Maximum speed (km/h)", "MAX_DRIVING_SPEED": "Maximum speed (km/h)",
        "MAX_WALKING_SPEED": "Walking speed (%)", "CAPACITY_MW": "Capacity (MW)",
        "SLEEPER_DISTANCE": "Sleeper spacing (m)", "PILLAR_DISTANCE": "Pillar distance (m)", "PILLAR_SPACING": "Pillar distance (m)",
        "CENTERLINE_SAMPLE_SPACING": "Sample spacing (m)", "PLACEMENT_CLEARANCE_RADIUS": "Clearance radius (m)",
        "VERTICAL_OFFSET": "Vertical offset (m)", "MINIMUM_RADIUS": "Minimum radius (m)",
        "MAXIMUM_SELECTABLE_RADIUS": "Maximum selectable radius (m)", "INITIAL_CURVE_RADIUS": "Initial curve radius (m)",
    }
    found = {}
    for record in raw["strings"]:
        variable = next((c["detail"] for c in record["contexts"] if c["kind"] == "VariableDeclaratorSyntax"), "")
        if not ((record["path"] == "DefinitionDraft.cs" and variable == "Scalars") or
                (record["path"] == "DefinitionFieldContract.cs" and variable in {"Curve", "Bridge", "Tunnel", "values"})):
            continue
        token = record["value"]
        if not re.fullmatch(r"[A-Z][A-Z0-9_]+", token):
            continue
        found.setdefault(token, {"key": "DefinitionField.Label." + token,
            "value": special.get(token, token.replace("_", " ").lower().title()),
            "comment": "Derived caption currently produced by DefinitionDraft.Label/Humanize. Translate the caption, never the definition token. Some fields are hidden by family-specific policy.",
            "sources": [{"path": record["path"], "line": record["line"]}, {"path": "DefinitionDraft.cs", "line": 38}]})
    return list(found.values())


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("raw", type=Path)
    parser.add_argument("--output", type=Path, default=Path(__file__).resolve().parents[2] / "Localization")
    parser.add_argument("--supplement", type=Path, action="append", default=[])
    parser.add_argument("--audit-output", type=Path, required=True, help="Build-output folder for the complete classified source audit.")
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    raw = json.loads(args.raw.read_text(encoding="utf-8-sig"))
    overrides_path = Path(__file__).with_name("overrides.json")
    overrides = json.loads(overrides_path.read_text(encoding="utf-8")) if overrides_path.exists() else {}
    key_index_path = args.output / "key-index.json"
    previous = json.loads(key_index_path.read_text(encoding="utf-8")) if key_index_path.exists() else {}
    keys: dict[str, dict] = {}
    key_casing: dict[str, str] = {}
    audit = []
    key_index = {}
    for record in raw["strings"]:
        identity = source_id(record)
        category, reason = classify(record)
        override = overrides.get(identity, {})
        category = override.get("category", category)
        reason = override.get("reason", reason)
        key = None
        if category != "excluded":
            value = override.get("value", record["value"])
            area = Path(record["path"]).stem.replace(".", "_")
            key = override.get("key") or previous.get(identity) or COMMON.get(value.strip())
            if key is None:
                key = area + "." + {"ui": "Text", "error": "Error", "navigation": "Navigation", "candidate": "Text"}.get(category, "Text") + "." + slug(value)
            existing_key = key_casing.get(key.casefold())
            if existing_key is not None:
                key = existing_key
                if keys[key]["value"] != value:
                    key += "." + hashlib.sha256(value.encode("utf-8")).hexdigest()[:8]
            key_casing[key.casefold()] = key
            key_index[identity] = key
            entry = keys.setdefault(key, {"value": value, "sources": [], "categories": set(), "arguments": [], "notes": set()})
            entry["sources"].append({"path": record["path"], "line": record["line"], "scope": record["scope"]})
            entry["categories"].add(category)
            if record["arguments"]:
                entry["arguments"].append({"source": f"{record['path']}:{record['line']}", "values": record["arguments"]})
            if category == "candidate":
                entry["notes"].add("Conservative prose candidate: verify its UI reachability when wiring localization.")
            if re.match(r"^\s|^[·:;,]", value) or value.rstrip().endswith((":", "·")):
                entry["notes"].add("Preserve punctuation/spacing; when wiring, prefer a complete surrounding message over separately translated fragments.")
        audit.append({"source": f"{record['path']}:{record['line']}", "scope": record["scope"], "value": record["value"],
                      "expression": record["expression"], "arguments": record["arguments"], "category": category, "reason": reason, "key": key})
    supplements = [derived_field_labels(raw)]
    supplements.extend(json.loads(path.read_text(encoding="utf-8-sig")) for path in args.supplement)
    for supplement in supplements:
        for record in supplement:
            key = record["key"]
            key = key_casing.get(key.casefold(), key)
            if key in keys and keys[key]["value"] != record["value"]:
                raise ValueError(f"Supplement key conflict: {key}")
            key_casing[key.casefold()] = key
            if re.search(r"[\x00-\x08\x0b\x0c\x0e-\x1f]", record["value"]):
                raise ValueError(f"Supplement contains non-UI control bytes: {key}")
            entry = keys.setdefault(key, {"value": record["value"], "sources": [], "categories": set(), "arguments": [], "notes": set()})
            entry["sources"].extend(record.get("sources", []))
            entry["categories"].add("supplement")
            entry["notes"].add(record.get("comment", "Supplemental UI text."))
    root = ET.Element("root")
    if len(keys) != len({key.casefold() for key in keys}):
        raise ValueError("Resource names must be unique without regard to case.")
    for name, value in {"resmimetype": "text/microsoft-resx", "version": "2.0", "reader": "System.Resources.ResXResourceReader, System.Windows.Forms", "writer": "System.Resources.ResXResourceWriter, System.Windows.Forms"}.items():
        ET.SubElement(ET.SubElement(root, "resheader", name=name), "value").text = value
    for key in sorted(keys):
        entry = keys[key]
        data = ET.SubElement(root, "data", {"name": key, "xml:space": "preserve"})
        ET.SubElement(data, "value").text = entry["value"]
        comments = ["English source. Preparation only; current UI is not bound to this resource.", "Sources: " + "; ".join(sorted({f"{s['path']}:{s['line']}" for s in entry["sources"]}))]
        for arg_set in entry["arguments"]:
            comments.append(arg_set["source"] + " placeholders: " + "; ".join("{"+str(i)+"} = "+v for i,v in enumerate(arg_set["values"])))
        comments.extend(sorted(entry["notes"]))
        ET.SubElement(data, "comment").text = re.sub(r"[\x00-\x08\x0b\x0c\x0e-\x1f]", lambda m: f"\\u{ord(m[0]):04x}", "\n".join(comments))
    ET.indent(root, space="  ")
    resource_bytes = ET.tostring(root, encoding="utf-8", xml_declaration=True)
    ET.fromstring(resource_bytes)  # Do not publish a catalogue the SDK cannot parse.
    temporary = args.output / "Strings.resx.tmp"
    temporary.write_bytes(resource_bytes)
    temporary.replace(args.output / "Strings.resx")
    (args.output / "key-index.json").write_text(json.dumps(key_index, ensure_ascii=False, sort_keys=True, indent=2)+"\n", encoding="utf-8")
    args.audit_output.mkdir(parents=True, exist_ok=True)
    (args.audit_output / "source-inventory.json").write_text(json.dumps({"schemaVersion":1,"files":raw["files"],"strings":audit}, ensure_ascii=False, indent=2)+"\n", encoding="utf-8")
    summary = {"files":len(raw["files"]),"expressions":len(audit),"resourceKeys":len(keys),"supplementEntries":sum(len(s) for s in supplements),"derivedFieldLabels":len(supplements[0]),"categories":dict(collections.Counter(a["category"] for a in audit)),"parseErrors":sum(len(f["parseErrors"]) for f in raw["files"])}
    (args.audit_output / "inventory-summary.json").write_text(json.dumps(summary, indent=2)+"\n", encoding="utf-8")
    print(json.dumps(summary, indent=2))


if __name__ == "__main__":
    main()
