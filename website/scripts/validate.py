"""Validate public feed contracts using only the Python standard library."""
import json
from datetime import datetime
from pathlib import Path
from urllib.parse import urlsplit, unquote
from release_catalog import component_name, launcher_version, require, validate_runtime_packages, workshop_id

ROOT = Path(__file__).resolve().parents[1] / "site"


def unique_keys(pairs):
    result = {}
    for key, value in pairs:
        require(key not in result, f"Duplicate JSON property: {key}")
        result[key] = value
    return result


def read(name, keys, version=1, root=ROOT):
    path = root / name
    data = read_feed(path, name)
    require(type(data) is dict and set(data) == {"schemaVersion", *keys}, f"Unexpected fields in {name}")
    require(type(data["schemaVersion"]) is int and data["schemaVersion"] == version, f"Unsupported schema in {name}")
    for key in keys:
        require(type(data[key]) is list, f"{name}: {key} must be an array")
    return data


def read_feed(path, label):
    require(path.stat().st_size <= 1024 * 1024, f"{label} exceeds 1 MiB")
    return json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=unique_keys)


def text(value, label):
    require(type(value) is str and value.strip() != "", f"{label} must be nonempty text")


def https(value):
    text(value, "URL")
    parsed = urlsplit(value)
    require(parsed.scheme == "https" and parsed.hostname and not parsed.username and not parsed.password
            and not any(c.isspace() for c in value), "Expected a public HTTPS URL without credentials")


def validate_workshop(rules, runtime_ids):
    require(type(rules) is dict and set(rules) == {'schemaVersion', 'requiredWorkshopIds', 'incompatibleWorkshopIds'}
            and type(rules['schemaVersion']) is int and rules['schemaVersion'] == 4, 'Expected Workshop schema 4')
    require(type(rules['requiredWorkshopIds']) is list and type(rules['incompatibleWorkshopIds']) is list,
            "Workshop requirements and exclusions must be arrays")
    required = set()
    for item in rules["requiredWorkshopIds"]:
        require(type(item) is dict and set(item) == {'id', 'type'} and item['type'] == 'content',
                "Workshop requirements must be content items with an ID")
        workshop_id(item["id"])
        require(item["id"] not in required, "Duplicate required Workshop ID")
        required.add(item["id"])
    incompatible = rules["incompatibleWorkshopIds"]
    for value in incompatible:
        workshop_id(value)
    require(len(incompatible) == len(set(incompatible)), "Duplicate incompatible Workshop ID")
    require(not required & set(incompatible), "A Workshop ID cannot be both required and incompatible")
    require(runtime_ids.isdisjoint(required) and runtime_ids.isdisjoint(incompatible),
            "Runtime Workshop IDs cannot also be required content or incompatible")


def feed_urls(data):
    urls = [(key, data.get(key, "")) for key in ("backupBackendUrl", "Bughook")]
    injector = data['injector']
    require(type(injector) is dict and set(injector) == {"version", "downloadUrl"}, "Invalid installer release fields")
    launcher_version(injector["version"], allow_unassigned=injector["downloadUrl"] == "")
    urls.append(("installer downloadUrl", injector["downloadUrl"]))
    urls.append(("releaseUrl", data["releaseUrl"]))
    for key, value in urls:
        require(type(value) is str, f"{key} must be a string")
        if not value:
            continue
        https(value)
        parsed = urlsplit(value)
        require(len(value) <= 2048 and not parsed.fragment and not any(c in value for c in ('\\', '"', '#')) and not any(ord(c) < 32 or ord(c) == 127 for c in value), f"Invalid {key}")
        if key == "backupBackendUrl":
            require(not parsed.query and parsed.path.endswith('/'), "Backup backend must be a directory URL ending in /")


def feed_banner(data):
    if "banner" in data:
        banner = data["banner"]
        require(type(banner) is dict and set(banner) == {"enabled", "img", "href", "height"}, "Invalid banner fields")
        require(type(banner["enabled"]) is bool, "Banner enabled must be boolean")
        require(type(banner["height"]) is int and 0 <= banner["height"] <= 800, "Banner height must be 0..800")
        for key in ("img", "href"):
            value = banner[key]
            require(type(value) is str and len(value) <= 2048, "Invalid banner URL")
            if not value:
                continue
            parsed = urlsplit(value)
            if parsed.scheme:
                https(value)
                require(not parsed.fragment and not any(c in value for c in ('\\', '"', '#'))
                        and not any(ord(c) < 32 or ord(c) == 127 for c in value), "Invalid banner URL")
            else:
                decoded = unquote(value)
                require(not decoded.startswith('/') and not any(c.isspace() or ord(c) < 32 or ord(c) == 127 or c in '\\":#' for c in decoded)
                        and not any(p in ('.', '..') for p in decoded.split('?', 1)[0].split('/')), "Invalid relative banner URL")
        require(not banner["enabled"] or bool(banner["img"]), "Enabled banner requires an image")


def validate_version(data):
    require(type(data) is dict and type(data.get("schemaVersion")) is int and data["schemaVersion"] == 5,
            "Expected version.json schema 5")
    require(set(data) - {"banner", "Bughook"} ==
            {"schemaVersion", "injector", "launcherPackage", "branches", "releaseUrl", "backupBackendUrl"},
            "Invalid version.json fields")
    feed_urls(data)
    feed_banner(data)
    return validate_runtime_packages(data["branches"], data["launcherPackage"])


def validate(root=ROOT):
    news = read("news.json", ["items"], root=root)
    ids = set()
    for item in news["items"]:
        require(type(item) is dict and {"id", "title", "publishedAt", "summary"} <= set(item)
                and set(item) <= {"id", "title", "publishedAt", "summary", "articleUrl", "imageUrl"}, "Invalid news fields")
        for key in ["id", "title", "publishedAt", "summary"]:
            text(item[key], key)
        require(item["id"] not in ids, "Duplicate news ID")
        ids.add(item["id"])
        require(datetime.fromisoformat(item["publishedAt"].replace("Z", "+00:00")).tzinfo is not None,
                "News publication date must include timezone")
        for key in ["articleUrl", "imageUrl"]:
            if key in item:
                https(item[key])

    updates = read("updates.json", ["releases"], root=root)
    channels = set()
    for item in updates["releases"]:
        require(type(item) is dict and set(item) == {"component", "channel", "version", "releaseUrl"}, "Invalid release fields")
        component_name(item["component"])
        require(item["channel"] in ("stable", "beta"), "Unknown release channel")
        text(item["version"], "version")
        https(item["releaseUrl"])
        key = (item["component"], item["channel"])
        require(key not in channels, "Only one current release per component/channel")
        channels.add(key)

    feed = read_feed(root / "version.json", "Version feed")
    runtime_ids = validate_version(feed)
    rules = read_feed(root / 'workshop.json', 'Workshop feed')
    validate_workshop(rules, runtime_ids)
    print(f"Valid: {len(news['items'])} news items, {len(updates['releases'])} releases, "
          f"{len(rules['requiredWorkshopIds'])} required and {len(rules['incompatibleWorkshopIds'])} incompatible mods")


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.parse_args()
    validate()
