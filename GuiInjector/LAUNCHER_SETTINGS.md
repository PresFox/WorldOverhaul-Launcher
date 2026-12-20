# Launcher settings

The launcher's active settings file is `WorldOverhaul/config/launcher/settings.ini`, resolved from the selected installation. Navigation remains in `WorldOverhaul/navigation.ini`. Component and infrastructure definitions retain their existing syntax.

The file is UTF-8 with flat `key=value` entries. Keys are case-insensitive; writers use lowercase snake case. Whitespace around the first `=` is ignored, further `=` characters belong to the value. Full-line `#` and `;` comments and empty lines are allowed. There are no sections or `$TOKEN` entries. Boolean values accept `0`, `1`, `false` and `true`; writers use `0` and `1`. Singleton keys cannot be repeated. Invalid values leave the previous file and active settings intact.

```ini
language=en
ui_mode=content_editor
release_branch=stable
steam_auto_refresh=1
steam_timeout_seconds=30
steam_download_timeout_seconds=1800
is_dev=0
launch_debug=0
auto_start=0
dll_allowed=0
```

`ui_mode=` stays blank until the user saves a choice. An absent key has the same effect. Its persisted values are `player`, `content_editor`, and `asset_creator` (the Content creator tier). Earlier mode aliases retain their original tier. Player shows gameplay controls. Content editor also shows definition editing. Content creator includes both levels and adds asset creation and advanced settings. Changing the mode immediately updates the visible tools. Settings changes update the same entry. Selecting a welcome card alone does not write it.

`language` defaults to `en` and is backfilled if absent. Tags such as `ru`, `sr-Cyrl` and `pt-BR` can be stored. This prepares localization only: the interface still uses English and the setting does not change process culture.

`injector_guid` stores the existing installation identity, generated on first use when the key is blank or absent. `discord_username` stores the locally supplied report name. `first_chance` is retained for compatibility, but first-chance capture remains always enabled.

Feed keys are `backend_url`, `backup_backend_url`, `version_url` and `news_url`. Empty optional URLs use `key=`. Relative feed paths stay relative on disk. A successful catalogue refresh saves the published backup feed directory. Existing files can retain `updates_url`, `compatibility_url`, `latest_injector_version` and `injector_download_url`. The launcher ignores those historical rows.

`release_branch` accepts `stable` and `beta`. The built-in backend is `https://presfox.github.io/WorldOverhaul-Launcher/`. Its schema 5 `version.json` supplies both component catalogues, the shared launcher package and Workshop rules. Home reads `news.json`, including release announcements. On upgrade the launcher migrates its former stock endpoint and maps a saved Experimental selection to Beta. Custom mirrors must serve the current schema.

The [standard settings file](distribution/config/launcher/settings.ini) declares optional preferences and generated records with blank values. With [`compare`](COMPONENT_PACKAGES.md#launcher-settings), each active key preserves all matching local rows. Omitting or commenting out a key removes its local values. Empty list entries add no subscriptions or records.

The launcher also persists its prepared branch metadata. Collection keys may repeat, with the existing compound value syntax:

```ini
required_workshop_id=123456789 COMPONENT 1.2.3
required_workshop_id=234567890 CONTENT
incompatible_workshop_id=345678901
branch_dll=123456789 bin/example.dll 1.2.3 <sha256>
retired_workshop_id=456789012
injector_workshop_id=567890123
retired_injector_workshop_id=678901234
component_restore=example enabled_component,another_component
debugger_startup=".echo ready"
```

The IDs above are examples, not release metadata. Branch switching and preparation maintain these entries. The updater can also add individual missing defaults through `appendSetting` with `path: "config/launcher/settings.ini"`, `section: ""`, an ordinary key and an explicit string `value` (which may be empty). Token keys, null presence values and non-empty sections are rejected. Existing keys are retained.

When the new file is absent, initialization converts the old root `injector.ini` once; it can also import the earlier `config/gui_injector/injector.ini` location. `$START` becomes `auto_start=1`, `$launchDebug` becomes `launch_debug=1`, and other presence flags become explicit boolean values. The original file remains untouched as a backup. Identity, mode, settings, comments, UTF-8 BOM and line endings are preserved. Once present, the new file always wins, including when it contains an error: invalid settings are reported rather than replaced from the old copy.

Installer defaults are never seeded over existing settings or ahead of pending migration. If an updater addition is the first operation to create the new path, the updater converts the old settings before applying `compare` or `appendSetting`. Normal saves validate first, preserve unrelated entries, and use atomic writes with external-change detection.
