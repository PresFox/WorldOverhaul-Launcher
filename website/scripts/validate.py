"""Validate public feed contracts using only the Python standard library."""
import json
import re
from datetime import datetime, timedelta, timezone
from pathlib import Path
from urllib.parse import urlsplit, unquote
from release_catalog import require, validate_runtime_packages, workshop_id

ROOT = Path(__file__).resolve().parents[1] / "site"
NEWS_TIMESTAMP = re.compile(r"[0-9]{4}-[0-9]{2}-[0-9]{2}T(?:[01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9]"
                            r"(?:\.[0-9]{1,7})?(Z|[+-][0-9]{2}:[0-5][0-9])")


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


def news_text(value, key, limit):
    text(value, key)
    # System.String.Length counts UTF-16 code units, including two for supplementary characters.
    require("\0" not in value and len(value.encode("utf-16-le")) <= 2 * limit, f"Invalid news {key}")


def news_date(value):
    match = NEWS_TIMESTAMP.fullmatch(value)
    require(match, "News date must be an ISO timestamp with timezone")
    # The UTC offset has whole minutes. Fractional seconds do not change range validation.
    zone = match.group(1).replace("Z", "+00:00")
    try:
        date = datetime.fromisoformat(value[:19] + zone)
        require(abs(date.utcoffset()) <= timedelta(hours=14), "News timezone offset exceeds 14 hours")
        date.astimezone(timezone.utc)
    except (ValueError, OverflowError) as error:
        raise ValueError("Invalid news date or UTC offset") from error


def news_url(value, key):
    news_text(value, key, 2048)
    require(not any(ord(c) < 32 or 127 <= ord(c) <= 159 or c in '\\"#' for c in value), f"Invalid news {key}")
    https(value)


def validate_workshop(required_items, incompatible, runtime_ids):
    require(type(required_items) is list and type(incompatible) is list,
            "Workshop requirements and exclusions must be arrays")
    required = set()
    for item in required_items:
        require(type(item) is dict and set(item) == {'id', 'type'} and item['type'] == 'content',
                "Workshop requirements must be content items with an ID")
        workshop_id(item["id"])
        require(item["id"] not in required, "Duplicate required Workshop ID")
        required.add(item["id"])
    for value in incompatible:
        workshop_id(value)
    require(len(incompatible) == len(set(incompatible)), "Duplicate incompatible Workshop ID")
    require(not required & set(incompatible), "A Workshop ID cannot be both required and incompatible")
    require(runtime_ids.isdisjoint(required) and runtime_ids.isdisjoint(incompatible),
            "Runtime Workshop IDs cannot also be required content or incompatible")


def feed_urls(data):
    for key in ("backupBackendUrl", "Bughook"):
        value = data.get(key, "")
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
            {"schemaVersion", "launcherPackage", "branches", "backupBackendUrl", "requiredWorkshopIds",
             "incompatibleWorkshopIds"},
            "Invalid version.json fields")
    feed_urls(data)
    feed_banner(data)
    runtime_ids = validate_runtime_packages(data["branches"], data["launcherPackage"])
    validate_workshop(data["requiredWorkshopIds"], data["incompatibleWorkshopIds"], runtime_ids)
    return runtime_ids


def validate(root=ROOT):
    extra_feeds = sorted(path.name for path in root.glob("*.json") if path.name not in {"version.json", "news.json"})
    require(not extra_feeds, f"Unexpected standalone JSON feeds: {', '.join(extra_feeds)}")
    news = read("news.json", ["items"], root=root)
    require(len(news["items"]) <= 100, "news.json may contain at most 100 items")
    ids = set()
    for item in news["items"]:
        require(type(item) is dict and {"id", "title", "publishedAt", "summary"} <= set(item)
                and set(item) <= {"id", "title", "publishedAt", "summary", "articleUrl", "imageUrl"}, "Invalid news fields")
        for key, limit in (("id", 120), ("title", 200), ("publishedAt", 64), ("summary", 20000)):
            news_text(item[key], key, limit)
        require(item["id"] not in ids, "Duplicate news ID")
        ids.add(item["id"])
        news_date(item["publishedAt"])
        for key in ["articleUrl", "imageUrl"]:
            if key in item:
                news_url(item[key], key)

    feed = read_feed(root / "version.json", "Version feed")
    validate_version(feed)
    print(f"Valid: {len(news['items'])} news items, "
          f"{len(feed['requiredWorkshopIds'])} required and {len(feed['incompatibleWorkshopIds'])} incompatible mods")


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.parse_args()
    validate()
