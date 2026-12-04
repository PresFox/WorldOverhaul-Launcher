# Launcher follow-up status

2026-09-12: implemented and validated offline. Live tester validation remains.

- [x] Workshop pagination: 50 visible cards, background metadata index and bounded visible-page previews. Tested with 1,001 items, search, navigation and bulk enable.
- [x] Final Workshop card and pager scroll above the fixed Play footer. Rendered at 1200x900.
- [x] Large logs: ZIP contains all Loader errors, last 500 messages per sender, crash/injector/game logs, and full Loader log only if compressed ZIP fits 10 MB. Originals retained.
- [x] Enable all eligible optional mods across the library, preserving required/incompatible rules.
- [x] Throttle repeated file/byte log messages; retain UI progress and diagnostic transitions.
- [x] Bug category multiselect and local read-only Discord MCP reader.
- [ ] Live Discord forum/tag verification: supplied channel currently returns HTTP 403 despite accepted bot credentials. Publish actual tag mapping once accessible.
- [ ] Tester validation with real large Workshop libraries and actual Discord report submission.
