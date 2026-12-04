"""Embedded in the distributed install-linux.sh by write-linux-helper.ps1."""
from __future__ import annotations

import argparse
from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import shlex
import shutil
import signal
import subprocess
import sys
import time
import traceback
import zlib

MSI_NAME = "@WORLDOVERHAUL_MSI_NAME@"
MSI_SHA256 = "@WORLDOVERHAUL_MSI_SHA256@"
CLEAN_RELEASE = "@WORLDOVERHAUL_CLEAN_RELEASE@" == "1"
APP_ID = "784150"
FLATPAK_ID = "com.github.Matoking.protontricks"
# 1.14 added STEAM_COMPAT_DATA_PATH support and removed the winetricks dependency
# for -c. Older releases cannot honor this helper's explicit prefix selection.
MIN_PROTONTRICKS = (1, 14, 0)
GUIDE = "https://github.com/Matoking/protontricks#installation"
RESET_ENV = ("WINEPREFIX", "WINEARCH", "WINE", "WINESERVER", "WINELOADER",
             "WINEDLLOVERRIDES", "STEAM_DIR", "STEAM_COMPAT_DATA_PATH",
             "PROTON_VERSION", "SteamAppId", "SteamGameId", "STEAM_COMPAT_APP_ID")
LOG = None


class SetupError(Exception):
    pass


class Cancelled(Exception):
    pass


def emit(message):
    print(message, flush=True)
    if LOG is not None:
        LOG.write(time.strftime("%Y-%m-%dT%H:%M:%S%z ") + message + "\n")
        LOG.flush()


def capture(args, env=None, timeout=20):
    try:
        result = subprocess.run(args, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                text=True, errors="replace", timeout=timeout)
        return result.returncode, result.stdout.strip()
    except (OSError, subprocess.TimeoutExpired) as error:
        return -1, str(error)


class Dialogs:
    def __init__(self, terminal=False):
        graphical = not terminal and (os.environ.get("DISPLAY") or os.environ.get("WAYLAND_DISPLAY"))
        self.gui = (shutil.which("zenity") or shutil.which("kdialog")) if graphical else None
        self.tty = None
        self.tty_out = None
        if not self.gui:
            try:
                # stdin contains the embedded Python program, not the user's answers.
                self.tty = open("/dev/tty", "r", encoding="utf-8")
                self.tty_out = open("/dev/tty", "w", encoding="utf-8", buffering=1)
            except OSError:
                pass

    def read(self, prompt):
        if self.tty is None:
            raise SetupError("Setup needs a terminal or Zenity/KDialog. Run 'bash install-linux.sh' in a terminal.")
        self.tty_out.write(prompt)
        answer = self.tty.readline()
        if not answer or answer.strip().lower() in ("q", "quit", "cancel"):
            raise Cancelled()
        return answer.strip()

    def run(self, zenity, kdialog):
        args = [self.gui] + (zenity if Path(self.gui).name == "zenity" else kdialog)
        result = subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, errors="replace")
        if result.returncode == 1:
            raise Cancelled()
        if result.returncode != 0:
            raise SetupError("Setup dialog failed: " + result.stderr.strip() + "\nRun again with --terminal for text prompts.")
        return result.stdout.strip()

    def choose(self, title, choices, default=0):
        if self.gui:
            rows = [part for i, label in enumerate(choices) for part in (str(i + 1), label)]
            value = self.run(["--list", "--title=WorldOverhaul setup", "--text=" + title, "--no-markup",
                              "--width=760", "--height=420", "--column=#", "--column=Choice"] + rows,
                             ["--title", "WorldOverhaul setup", "--menu", title] + rows + ["--default", str(default + 1)])
            if not value:
                raise Cancelled()
            return int(value) - 1
        emit("\n" + title)
        for i, label in enumerate(choices):
            emit("  {}. {}{}".format(i + 1, label, " [default]" if i == default else ""))
        while True:
            answer = self.read("Choice [{}] (q cancels): ".format(default + 1))
            if not answer:
                return default
            if answer.isdecimal() and 1 <= int(answer) <= len(choices):
                return int(answer) - 1

    def file(self, title, directory=False, initial=None):
        if self.gui:
            value = self.run(["--file-selection", "--title=" + title] + (["--directory"] if directory else []) +
                             (["--filename=" + str(initial)] if initial else []),
                             ["--title", title, "--getexistingdirectory" if directory else "--getopenfilename", str(initial or Path.home())])
        else:
            value = self.read(title + (" [{}]".format(initial) if initial else "") + ": ") or str(initial or "")
        if not value:
            raise Cancelled()
        return Path(value).expanduser().resolve()

    def yes(self, question, default=True):
        if self.gui and Path(self.gui).name == "zenity":
            # Question buttons provide a real preselected default, unlike list rows.
            args = [self.gui, "--question", "--no-markup", "--title=WorldOverhaul setup", "--width=720",
                    "--text=" + question, "--ok-label=Yes", "--cancel-label=No"]
            if not default:
                args.append("--default-cancel")
            code = subprocess.run(args).returncode
            if code not in (0, 1):
                raise SetupError("Could not display setup question. Run again with --terminal.")
            return code == 0
        return self.choose(question, ["Yes", "No"], 0 if default else 1) == 0

    def notice(self, message, error=False):
        emit(message)
        if self.gui:
            try:
                self.run(["--error" if error else "--info", "--title=WorldOverhaul setup", "--text=" + message,
                          "--width=720", "--no-markup"],
                         ["--title", "WorldOverhaul setup", "--error" if error else "--msgbox", message])
            except (SetupError, Cancelled):
                pass


def version_tuple(text):
    match = re.search(r"\bprotontricks\s+\(?(\d+)\.(\d+)\.(\d+)", text, re.I)
    return tuple(map(int, match.groups())) if match else ()


@dataclass
class ProtonTool:
    command: list
    version: tuple
    description: str
    flatpak: bool = False


def proton_tools():
    found, candidates = [], []
    # pipx can be outside PATH or shadowed by an old distro package.
    for folder in [Path.home() / ".local/bin"] + [Path(p) for p in os.get_exec_path() if p]:
        candidate = folder / "protontricks"
        if candidate.is_file() and os.access(candidate, os.X_OK) and candidate not in candidates:
            candidates.append(candidate)
    for candidate in candidates:
        code, output = capture([str(candidate), "--version"])
        version = version_tuple(output) if code == 0 else ()
        emit("Protontricks {}: {}".format(candidate, output))
        found.append(ProtonTool([str(candidate)], version, "{} ({})".format(output, candidate)))
    flatpak = shutil.which("flatpak")
    if flatpak:
        for scope in ("--user", "--system"):
            if capture([flatpak, "info", scope, FLATPAK_ID])[0] != 0:
                continue
            command = [flatpak, "run", scope, "--command=protontricks"]
            code, output = capture(command + [FLATPAK_ID, "--version"])
            version = version_tuple(output) if code == 0 else ()
            emit("Flatpak Protontricks {}: {}".format(scope, output))
            found.append(ProtonTool(command, version, "Flatpak {} {}".format(scope, output), True))
    return sorted(found, key=lambda tool: tool.version, reverse=True)


def vdf(path):
    """Text KeyValues only; Protontricks owns binary appinfo and Proton selection."""
    if not path.is_file():
        return {}
    tokens = re.findall(r'//[^\n]*|"(?:\\.|[^"\\])*"|[{}]|[^\s{}"]+', path.read_text(encoding="utf-8-sig", errors="replace"))
    tokens = [t for t in tokens if not t.startswith("//")]
    root, stack, key = {}, [], None
    current = root
    for token in tokens:
        if token == "{":
            if key is None:
                raise SetupError("Malformed Steam metadata: " + str(path))
            child = {}
            current[key.lower()] = child
            stack.append(current)
            current, key = child, None
        elif token == "}":
            if not stack or key is not None:
                raise SetupError("Malformed Steam metadata: " + str(path))
            current = stack.pop()
        else:
            value = re.sub(r'\\([\\"])', r'\1', token[1:-1]) if token.startswith('"') else token
            if key is None:
                key = value
            else:
                current[key.lower()], key = value, None
    if stack or key is not None:
        raise SetupError("Incomplete Steam metadata: " + str(path))
    return root


def child_case(folder, name):
    path = folder / name
    if not path.exists() and folder.is_dir():
        return next((p for p in folder.iterdir() if p.name.lower() == name.lower()), path)
    return path


@dataclass
class SteamGame:
    root: Path
    library: Path
    game: Path
    prefix: Path


def steam_games(appid, extra_roots=()):
    roots = list(extra_roots) + [Path.home() / suffix for suffix in
             (".local/share/Steam", ".steam/steam", ".steam/root",
              ".var/app/com.valvesoftware.Steam/data/Steam", "snap/steam/common/.local/share/Steam")]
    if os.environ.get("STEAM_DIR"):
        roots.insert(0, Path(os.environ["STEAM_DIR"]).expanduser())
    seen, games = set(), []
    for root in roots:
        root = root.resolve()
        if root in seen or not root.is_dir():
            continue
        seen.add(root)
        try:
            apps = child_case(root, "steamapps")
            data = vdf(child_case(apps, "libraryfolders.vdf")).get("libraryfolders", {})
            libraries = [root]
            for key, entry in data.items():
                value = entry.get("path") if isinstance(entry, dict) else entry if key.isdecimal() else None
                if value:
                    libraries.append(Path(value).expanduser().resolve())
            for library in dict.fromkeys(libraries):
                steamapps = child_case(library, "steamapps")
                state = vdf(steamapps / ("appmanifest_" + appid + ".acf")).get("appstate", {})
                install = state.get("installdir")
                if not install:
                    continue
                common = child_case(steamapps, "common")
                folder = (common / install).resolve()
                folder.relative_to(common.resolve())
                game = child_case(folder, "SOVIET64.exe")
                if game.is_file():
                    games.append(SteamGame(root, library, game.resolve(), (steamapps / "compatdata" / appid / "pfx").resolve()))
        except (OSError, ValueError, SetupError, AttributeError) as error:
            emit("Steam discovery warning for {}: {}".format(root, error))
    return games


def existing_path(value, label, directory=False):
    path = Path(value).expanduser().resolve()
    if not (path.is_dir() if directory else path.is_file()):
        raise SetupError(label + " not found: " + str(path))
    if any(c in str(path) for c in "\r\n\0"):
        raise SetupError(label + " contains unsupported control characters.")
    return path


def select_msi(script, override, ui):
    packaged = not MSI_NAME.startswith("@")
    expected = script.parent / MSI_NAME if packaged else None
    if override:
        selected = existing_path(override, "MSI")
    elif expected and expected.is_file():
        selected = expected.resolve()
    else:
        nearby = sorted(script.parent.glob("WorldOverhaul-*-win-x64.msi")) if not packaged else []
        selected = nearby[0].resolve() if len(nearby) == 1 else existing_path(
            ui.file("Select " + (MSI_NAME if packaged else "the WorldOverhaul MSI"), initial=expected or script.parent), "MSI")
    if selected.suffix.lower() != ".msi":
        raise SetupError("Select a WorldOverhaul .msi installer.")
    if packaged and not override and selected.name != MSI_NAME:
        raise SetupError("This script belongs to {}. Download that MSI beside the script and run it again.".format(MSI_NAME))
    digest = hashlib.sha256()
    with selected.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    emit("MSI: {}\nSHA256: {}".format(selected, digest.hexdigest()))
    # Detects wrong/damaged downloads; not a substitute for publisher verification.
    if packaged and digest.hexdigest() != MSI_SHA256:
        raise SetupError("MSI checksum does not match this release's script. Download both from the same official release again.")
    return selected


@dataclass
class Environment:
    mode: str
    prefix: Path
    game: Path
    appid: str
    wine: str = ""
    winepath: str = ""
    tool: ProtonTool = None
    steam: SteamGame = None
    proton_version: str = ""

    def values(self):
        values = {"WO_EXPECTED_PREFIX": str(self.prefix), "WO_GAME_EXE": str(self.game),
                  "WO_INJECTOR": str(self.game.parent / "WorldOverhaul/worldOverhaul.exe")}
        if self.mode == "wine":
            values.update(WINEPREFIX=str(self.prefix), WO_WINE=self.wine, WO_WINEPATH=self.winepath)
        else:
            values.update(STEAM_DIR=str(self.steam.root), STEAM_COMPAT_DATA_PATH=str(self.prefix.parent))
            if self.proton_version:
                values["PROTON_VERSION"] = self.proton_version
        return values

    def command(self, shell_code, extra=None):
        values = self.values()
        values.update(extra or {})
        env = {key: value for key, value in os.environ.items() if key not in RESET_ENV and not key.startswith("WO_")}
        env.update(values)
        if self.mode == "wine":
            return ["/bin/bash", "-c", shell_code], env
        args = list(self.tool.command)
        if self.tool.flatpak:
            paths = {self.game.parent, self.steam.root, self.steam.library, self.prefix.parent}
            for key in ("WO_MSI", "WO_MSI_LOG"):
                if values.get(key):
                    paths.add(Path(values[key]).parent)
            for path in sorted(paths):
                if ":" in str(path):
                    raise SetupError("Flatpak filesystem paths containing ':' are unsupported. Use native Protontricks for this path.")
                args.append("--filesystem=" + str(path))
            args += ["--unset-env=" + key for key in RESET_ENV if key not in values]
            args += ["--env=" + key + "=" + value for key, value in values.items()]
            args.append(FLATPAK_ID)
        return args + ["-c", shell_code, self.appid], env


def choose_environment(args, games, ui):
    tools = proton_tools()
    eligible = [tool for tool in tools if tool.version >= MIN_PROTONTRICKS]
    wine, winepath = shutil.which("wine"), shutil.which("winepath")
    wine_code, wine_text = capture([wine, "--version"]) if wine else (-1, "not installed")
    emit("Wine: " + wine_text)
    if not tools:
        emit("Protontricks: not installed (checked PATH, ~/.local/bin and Flatpak)")
    mode = "proton" if args.proton else "wine" if args.wine_prefix else None
    if mode is None:
        mode = ("proton", "wine")[ui.choose(
            "Choose how WorldOverhaul and the game should run.\nFor a Linux Steam game, use Proton. Keep Steam running and logged in.\n"
            "Plain Wine uses an existing Wine prefix and its Steam setup.",
            ["Steam / Proton (recommended) â€” " + (eligible[0].description if eligible else "Protontricks setup required"),
             "Plain Wine â€” " + wine_text])]
    if mode == "proton" and not eligible:
        details = "\n".join(tool.description for tool in tools) or "No installation detected."
        raise SetupError("Protontricks 1.14.0 or newer is required to preserve the selected Steam prefix.\n" + details +
                         "\nInstall/update Protontricks with Discover / a Flatpak software manager (Steam Deck), or pipx.\n"
                         "Older distro packages can be incompatible with current Steam.\nInstructions: " + GUIDE +
                         "\nThen run this same script again. No Proton executable on PATH is needed.")
    if mode == "wine" and (wine_code != 0 or not winepath):
        raise SetupError("Plain Wine needs working wine and winepath commands. Install Wine with your distribution's software manager,\n"
                         "or run setup again and choose Steam / Proton. Setup will not silently switch environments.")
    if args.game:
        game = existing_path(args.game, "Game executable")
    else:
        unique = list(dict.fromkeys(entry.game for entry in games))
        selected = ui.choose("Select your Soviet Republic installation", [str(p) for p in unique] + ["Browse for SOVIET64.exeâ€¦"])
        game = unique[selected] if selected < len(unique) else existing_path(ui.file("Select SOVIET64.exe"), "Game executable")
    if game.name.lower() != "soviet64.exe":
        raise SetupError("Select the game's SOVIET64.exe.")
    if mode == "wine":
        if args.wine_prefix:
            prefix = existing_path(args.wine_prefix, "Wine prefix", True)
        else:
            candidates = list(dict.fromkeys(Path(p).expanduser().resolve() for p in
                [os.environ.get("WINEPREFIX", ""), str(Path.home() / ".wine")] if p))
            candidates = [p for p in candidates if (p / "system.reg").is_file()]
            selected = ui.choose("Select the existing Wine prefix used for this game", [str(p) for p in candidates] + ["Browse for a Wine prefixâ€¦"])
            prefix = candidates[selected] if selected < len(candidates) else ui.file("Select the Wine prefix containing system.reg", True)
        if not (prefix / "system.reg").is_file():
            raise SetupError("Not an initialized Wine prefix: " + str(prefix) + "\nInitialize the intended game environment in Wine first, then rerun setup.")
        return Environment(mode, prefix, game, args.appid, wine=wine, winepath=winepath)
    matching = [entry for entry in games if entry.game == game]
    if not matching:
        root = ui.file("Select your Steam folder (containing steamapps) to find this game's Proton environment", directory=True)
        matching = [entry for entry in steam_games(args.appid, [root]) if entry.game == game]
    if not matching:
        raise SetupError("The selected game is not registered in that Steam installation. Start it once from Steam with Proton, close it, then rerun setup.")
    entry = matching[0] if len(matching) == 1 else matching[ui.choose("Choose the Steam installation for this game", [str(p.root) for p in matching])]
    prefix = entry.prefix
    if os.environ.get("STEAM_COMPAT_DATA_PATH"):
        prefix = Path(os.environ["STEAM_COMPAT_DATA_PATH"]).expanduser().resolve() / "pfx"
    if not (prefix / "system.reg").is_file():
        raise SetupError("Game Proton prefix not initialized: " + str(prefix) +
                         "\nIn Steam, select the game's Proton compatibility tool, start the game once, close it, and rerun setup.")
    tool = eligible[0] if len(eligible) == 1 else eligible[ui.choose("Choose Protontricks (version and location)", [t.description for t in eligible])]
    return Environment(mode, prefix, game, args.appid, tool=tool, steam=entry,
                       proton_version=os.environ.get("PROTON_VERSION", ""))


# Constant shell code; user paths travel as environment data, never shell source.
CHECK_PREFIX = r'''
set -eu
test -n "${WINEPREFIX:-}" || { echo 'Runner did not select a Wine prefix'; exit 1; }
actual=$(readlink -f -- "$WINEPREFIX")
expected=$(readlink -f -- "$WO_EXPECTED_PREFIX")
test "$actual" = "$expected" || { echo "Wrong prefix: $actual (expected $expected)"; exit 1; }
test -f "$actual/system.reg" || { echo 'Prefix is not initialized'; exit 1; }
winebin=${WO_WINE:-wine}
winepathbin=${WO_WINEPATH:-winepath}
'''
PROBE = CHECK_PREFIX + r'''
printf 'Selected prefix: %s\nWine executable: ' "$actual"
command -v "$winebin"
"$winebin" --version
printf 'Proton path: %s\nSteam root: %s\n' "${PROTON_PATH:-not selected}" "${STEAM_DIR:-not selected}"
test -f "$WO_GAME_EXE" || { echo 'Game is inaccessible in this environment'; exit 1; }
game=$("$winepathbin" -w "$WO_GAME_EXE")
printf 'Mapped game: %s\n' "$game"
echo WORLDOVERHAUL_ENVIRONMENT_OK
'''
INSTALL = CHECK_PREFIX + r'''
test -f "$WO_MSI" || { echo 'MSI is inaccessible in this environment'; exit 1; }
package=$("$winepathbin" -w "$WO_MSI")
game=$("$winepathbin" -w "$WO_GAME_EXE")
log=$("$winepathbin" -w "$WO_MSI_LOG")
cd -- "$(dirname -- "$WO_GAME_EXE")"
set +e
if [ "$WO_OPERATION" = uninstall ]; then
    "$winebin" msiexec /x "$package" /qf /norestart '/L*V' "$log" "HELPERGAME=$game" "ADDSTEAM=0"
else
    "$winebin" msiexec /i "$package" /qf /norestart '/L*V' "$log" "GAMEEXE=$game" "HELPERGAME=$game" "ADDSTEAM=0"
fi
code=$?
printf '\nWORLDOVERHAUL_MSI_EXIT=%s\n' "$code"
exit "$code"
'''
LAUNCH = CHECK_PREFIX + r'''
cd -- "$(dirname -- "$WO_INJECTOR")"
exec "$winebin" start /wait /unix "$WO_INJECTOR"
'''


def msi_result(path, process_code, runner_log=None):
    """Unix can truncate MSI exit codes; consult this invocation's fresh verbose log."""
    if not path.is_file() or path.stat().st_size == 0:
        raise SetupError("Windows Installer produced no verbose log (runner exit {}). The MSI may never have started.\n"
                         "See install-linux.log for the runner error.".format(process_code))
    with path.open("rb") as stream:
        head = stream.read(2)
        stream.seek(max(0, path.stat().st_size - 131072))
        data = stream.read()
    text = data.decode("utf-16-le" if head == b"\xff\xfe" or b"\0" in head else "utf-8", errors="replace")
    matches = re.findall(r"MainEngineThread is returning (\d+)", text)
    full_code = int(matches[-1]) if matches else None
    if full_code in (0, 3010) and process_code in (0, full_code & 255):
        return full_code
    if full_code is None and process_code == 0 and runner_log:
        # Wine's MSI logs need not contain the Windows engine's English closing line.
        # Require our shell's post-msiexec status as well as a new nonempty MSI log.
        with runner_log.open("rb") as stream:
            stream.seek(max(0, runner_log.stat().st_size - 16384))
            statuses = re.findall(rb"^WORLDOVERHAUL_MSI_EXIT=(\d+)\r?$", stream.read(), re.M)
        if statuses and statuses[-1] == b"0":
            return 0
    if full_code == 1602:
        reason = "Windows Installer returned 1602 (canceled or unable to complete its UI)."
    elif full_code == 1638:
        reason = "Windows Installer reports another version installed. Use a newer release for updates."
    elif full_code == 1605:
        reason = "This MSI version is not installed in the selected prefix. To uninstall, select the MSI for the installed release."
    else:
        reason = "MSI did not confirm success (runner {}, MSI {}).".format(process_code, full_code if full_code is not None else "unknown")
    raise SetupError(reason + "\nVerbose MSI log: " + str(path) + "\nNo shortcuts were changed and the launcher was not started.")


def shortcut_paths(environment):
    # Keep old helper IDs, so updating replaces owned shortcuts instead of duplicating them.
    prefix = str(environment.prefix) if environment.mode == "wine" else ""
    key = hashlib.sha256(("{}\n{}\n{}\n{}\n".format(environment.game, environment.mode, environment.appid, prefix)).encode()).hexdigest()[:16]
    base = Path(os.environ.get("XDG_DATA_HOME", str(Path.home() / ".local/share")))
    code, desktop = capture(["xdg-user-dir", "DESKTOP"])
    desktop = Path(desktop) if code == 0 and Path(desktop).is_absolute() else Path.home() / "Desktop"
    return key, base / "worldoverhaul" / ("launch-" + key + ".sh"), {
        "menu": base / "applications" / ("worldoverhaul-" + key + ".desktop"),
        "desktop": desktop / ("worldoverhaul-" + key + ".desktop")}


def desktop_quote(value):
    # Exec arguments have both Desktop Entry string escaping and Exec argument escaping.
    value = '"' + re.sub(r'([\\"`$])', r'\\\1', value.replace("%", "%%")) + '"'
    return value.replace("\\", "\\\\")


def launcher_script(environment):
    command, _ = environment.command(LAUNCH)
    content = "set -eu\nunset " + " ".join(RESET_ENV) + "\nunset WO_WINE WO_WINEPATH\n"
    for name, value in environment.values().items():
        content += "export " + name + "=" + shlex.quote(value) + "\n"
    content += r'''
logdir="${XDG_STATE_HOME:-$HOME/.local/state}/worldoverhaul"
mkdir -p -- "$logdir"
log="$logdir/launch-linux.log"
set +e
'''
    content += shlex.join(command) + ' >"$log" 2>&1\n'
    content += r'''
code=$?
if [ "$code" -ne 0 ]; then
    message="WorldOverhaul's launch environment exited with status $code. See $log for details."
    printf '%s\n' "$message" >&2
    if command -v zenity >/dev/null 2>&1; then
        zenity --error --no-markup --title='WorldOverhaul launch' --text="$message"
    elif command -v kdialog >/dev/null 2>&1; then
        kdialog --title 'WorldOverhaul launch' --error "$message"
    fi
fi
exit "$code"
'''
    return content



def shortcuts(environment, selections, remove=False, keep_wrapper=False):
    key, wrapper, targets = shortcut_paths(environment)
    marker = "# WorldOverhaul installer integration " + key
    paths = [wrapper] + list(targets.values())
    for path in paths:
        if path.is_symlink() or (path.exists() and marker not in path.read_text(encoding="utf-8")):
            raise SetupError("Refusing to modify an unowned shortcut: " + str(path))
    if remove:
        for path in paths:
            if path == wrapper and keep_wrapper:
                # Steam still launches this wrapper, so it stays until the
                # installer-owned Steam shortcut is gone.
                emit("Kept the WorldOverhaul launch wrapper Steam still uses: " + str(path))
                continue
            if path.exists():
                path.unlink()
                emit("Removed owned shortcut: " + str(path))
        return
    content = "#!/usr/bin/env bash\n" + marker + "\n" + launcher_script(environment)
    entry = marker + "\n[Desktop Entry]\nType=Application\nName=WorldOverhaul\nComment=Launch WorldOverhaul in the selected game environment\nExec=/bin/bash " + desktop_quote(str(wrapper)) + "\nTerminal=false\nCategories=Game;\n"
    outputs = {targets[name]: entry for name, enabled in selections.items() if enabled and name in targets}
    # A Steam library entry launches the same wrapper, so keep it whenever any
    # entry point is enabled, including a Steam-only selection, and while an
    # installer-owned Steam registration still points at it.
    if keep_wrapper or any(selections.get(name) for name in ("desktop", "menu", "steam")):
        outputs[wrapper] = content
    for path, text in outputs.items():
        path.parent.mkdir(parents=True, exist_ok=True)
        with path.open("w", encoding="utf-8", newline="\n") as stream:
            stream.write(text)
        path.chmod(0o755)
        emit("Created/updated: " + str(path))
    for path in paths:
        if path not in outputs and path.exists():
            path.unlink()


# --- Steam library integration ------------------------------------------------
# The Steam shortcut is an optional convenience: every failure below leaves the
# completed installation untouched and only explains why the shortcut was not
# added. Steam's own files are never written while its client is running.
STEAM_ARTWORK = ("cover", "landscape", "hero", "logo", "icon")
STEAM_GRID_SUFFIX = {"cover": "p", "landscape": "", "hero": "_hero", "logo": "_logo", "icon": "_icon"}
# Steam accepts PNG and JPEG grid artwork. WorldOverhaul installs its bundled
# files with their own extension, so a user's JPEG files are never overwritten.
STEAM_ARTWORK_EXTENSIONS = (".png", ".jpg")
STEAM_ARTWORK_NAME = re.compile(r"^[0-9]{1,10}(p|_hero|_logo|_icon)?\.(png|jpg)$")
# The Steam client's own programs, relative to one client root. A game installed
# under the same root (steamapps/common/...), a Wine process, our own launcher and
# an arbitrary command line that merely mentions the root are never the client.
STEAM_CLIENT_PROGRAMS = ("steam", "linux32/steam", "linux64/steam",
                         "ubuntu12_32/steam", "ubuntu12_64/steam", "bin/steam")
# An explicit installer marker on entries this installer created. Ownership is
# otherwise taken from the per-user state file, so a shortcut the player made by
# hand is never adopted merely because it points at our launcher.
STEAM_OWNER_FIELD = "WorldOverhaulOwner"
STEAM_OWNER_TOKEN = "WorldOverhaul"
BASE_GAME_ID = 784150
STEAM_ENTRY_NAME = "WorldOverhaul"
# A real shortcuts catalogue is a few kilobytes; anything far larger is corrupt
# input rather than a shortcut list. The root object, its entries and their
# children also stay shallow in real files.
STEAM_MAX_CATALOGUE_BYTES = 16 * 1024 * 1024
STEAM_MAX_VDF_DEPTH = 32


class SteamVdfError(SetupError):
    pass


@dataclass
class SteamLibrary:
    root: Path
    account: str

    def label(self):
        return "{} (Steam user {})".format(self.root, self.account)

    def userdata(self):
        return self.root / "userdata" / self.account

    def catalogue(self):
        return self.userdata() / "config" / "shortcuts.vdf"

    def grid(self):
        return self.userdata() / "config" / "grid"


@dataclass
class SteamOutcome:
    ok: bool
    message: str = ""
    changed: bool = False


@dataclass
class SteamCloseOutcome:
    """Result of the bounded close gate.

    closed is the truthful gate result; closed_by_installer records that this
    invocation actually stopped a running client and therefore must start it
    again before the launcher is allowed to run.
    """
    closed: bool
    closed_by_installer: bool = False
    skipped: bool = False

    def __bool__(self):
        return self.closed


@dataclass
class SteamLaunchOutcome:
    ok: bool
    ready: bool
    message: str = ""


def _cstring(data, offset):
    end = data.find(b"\0", offset)
    if end < 0:
        raise SteamVdfError("Malformed binary Steam metadata (unterminated string).")
    return data[offset:end], end + 1


def _vdf_object(data, offset, depth=0):
    """One object node: 0x00 key 0x00 <children> 0x08, as Steam stores them."""
    if depth > STEAM_MAX_VDF_DEPTH:
        raise SteamVdfError("Binary Steam metadata nests deeper than the supported catalogue.")
    if offset >= len(data) or data[offset] != 0x00:
        raise SteamVdfError("Malformed binary Steam metadata (expected an object).")
    key, offset = _cstring(data, offset + 1)
    children, offset = _vdf_body(data, offset, depth + 1)
    return (0x00, key, children), offset


def _vdf_body(data, offset, depth=0):
    if depth > STEAM_MAX_VDF_DEPTH:
        raise SteamVdfError("Binary Steam metadata nests deeper than the supported catalogue.")
    nodes = []
    while True:
        if offset >= len(data):
            raise SteamVdfError("Malformed binary Steam metadata (truncated entry).")
        marker = data[offset]
        if marker == 0x08:
            return nodes, offset + 1
        if marker == 0x00:
            node, offset = _vdf_object(data, offset, depth)
            nodes.append(node)
            continue
        if marker not in (0x01, 0x02):
            raise SteamVdfError("Unsupported binary Steam metadata type 0x{:02x}.".format(marker))
        key, offset = _cstring(data, offset + 1)
        if marker == 0x01:
            value, offset = _cstring(data, offset)
        else:
            if offset + 4 > len(data):
                raise SteamVdfError("Malformed binary Steam metadata (truncated integer).")
            value = int.from_bytes(data[offset:offset + 4], "little", signed=True)
            offset += 4
        nodes.append((marker, key, value))


def _serialize_object(nodes):
    out = bytearray()
    for marker, key, value in nodes:
        out.append(marker)
        out += key + b"\0"
        if marker == 0x00:
            out += _serialize_object(value)
        elif marker == 0x01:
            out += value + b"\0"
        else:
            out += int(value).to_bytes(4, "little", signed=True)
    out += b"\x08"
    return bytes(out)


def parse_shortcuts(data):
    """Parse shortcuts.vdf, preserving every unrelated field and entry."""
    if not data:
        raise SteamVdfError("Binary Steam metadata is empty.")
    if len(data) > STEAM_MAX_CATALOGUE_BYTES:
        raise SteamVdfError("Binary Steam metadata is larger than the supported shortcuts catalogue size.")
    node, offset = _vdf_object(data, 0)
    if node[1].lower() != b"shortcuts":
        raise SteamVdfError("Binary Steam metadata is not a shortcuts catalogue.")
    # The "shortcuts" object ends with its own 0x08 end marker and Valve writes
    # one more 0x08 that ends the whole document, so a real shortcuts.vdf is
    # "... entries 0x08 0x08". Accept that canonical terminator, and the
    # redundant terminators other shortcut managers leave behind, but never any
    # other trailing byte.
    while offset < len(data):
        if data[offset] != 0x08:
            raise SteamVdfError("Binary Steam metadata has trailing bytes.")
        offset += 1
    return node[2]


def serialize_shortcuts(entries):
    # Valve ends the document with one more end marker after the "shortcuts"
    # object. Steam-written catalogues contain it, so every file WorldOverhaul
    # writes carries it too.
    return b"\x00shortcuts\x00" + _serialize_object(entries) + b"\x08"


def vdf_text(nodes, name):
    wanted = name.lower().encode()
    for marker, key, value in nodes:
        if marker == 0x01 and key.lower() == wanted:
            return value
    return None


def vdf_int(nodes, name):
    wanted = name.lower().encode()
    for marker, key, value in nodes:
        if marker == 0x02 and key.lower() == wanted:
            return value
    return None


def vdf_put(nodes, name, marker, value):
    wanted = name.lower().encode()
    for index, (_, key, _) in enumerate(nodes):
        if key.lower() == wanted:
            nodes[index] = (marker, key, value)
            return
    nodes.append((marker, name.encode(), value))


def crc32(text):
    return zlib.crc32(text.encode("utf-8")) & 0xFFFFFFFF


def unsigned_id(value):
    return value & 0xFFFFFFFF


def steam_artwork_name(slot, identifier, extension=".png"):
    return str(unsigned_id(identifier)) + STEAM_GRID_SUFFIX[slot] + extension


def _safe_artwork_name(name):
    """A plain Steam grid filename, never a path into another directory."""
    return isinstance(name, str) and bool(STEAM_ARTWORK_NAME.match(name))


def _artwork_source(artwork_dir, slot):
    """The bundled artwork for one slot: the PNG wins over a JPEG alternative."""
    for extension in STEAM_ARTWORK_EXTENSIONS:
        candidate = Path(artwork_dir) / (slot + extension)
        if candidate.is_file():
            return candidate
    return None


def allocate_steam_id(entries, seed):
    """Collision-safe unsigned id; never derived from the display name alone."""
    used = {BASE_GAME_ID}
    for entry in entries:
        stored = vdf_int(entry_fields(entry), "appid")
        if stored is not None:
            used.add(unsigned_id(stored))
    attempt, candidate = 0, crc32(seed) | 0x80000000
    while unsigned_id(candidate) in used and attempt < 4096:
        candidate = crc32(seed + "#" + str(attempt)) | 0x80000000
        attempt += 1
    while unsigned_id(candidate) in used:
        candidate += 1
    return candidate - 0x100000000 if candidate >= 0x80000000 else candidate


def _next_index(entries):
    indexes = [int(key) for marker, key, _ in entries if key.isdigit()]
    return str(max(indexes) + 1) if indexes else "0"


def entry_fields(entry):
    """The child fields of a parsed catalogue entry node (marker 0x00)."""
    if not isinstance(entry, tuple) or len(entry) != 3 or entry[0] != 0x00 or not isinstance(entry[2], list):
        raise SteamVdfError("Malformed binary Steam metadata (expected a catalogue entry).")
    return entry[2]


def steam_quote_path(value):
    return '"' + str(value) + '"'


def steam_start_dir(start_dir):
    """Steam records the working directory quoted and with a trailing separator."""
    return '"' + str(start_dir).rstrip("/") + '/"'


def _quoted_text(value):
    """The bare value of a Steam field that is stored quoted."""
    text = value if isinstance(value, str) else value.decode("utf-8", "replace")
    if len(text) >= 2 and text.startswith('"') and text.endswith('"'):
        return text[1:-1]
    return text


def _entry_launches_wrapper(fields, launcher):
    """True when this catalogue entry starts exactly this launcher wrapper.

    Steam records the executable quoted. An entry that starts the wrapper through
    a literal bash executable (Exe=/bin/bash with the quoted wrapper in
    LaunchOptions) is the same wrapper and runner, so it counts too. Path
    comparison follows the platform: exact on Linux, case-folded on Windows.
    """
    executable = _entry_text(fields, "Exe")
    if not executable:
        return False
    wanted = steam_key(launcher)
    path = _quoted_text(executable)
    if path and steam_key(path) == wanted:
        return True
    if not path:
        return False
    if os.path.basename(path.replace("\\", "/")).lower() not in ("bash", "bash.exe"):
        return False
    try:
        parts = shlex.split(_entry_text(fields, "LaunchOptions") or "")
    except ValueError:
        return False
    return bool(parts) and steam_key(_quoted_text(parts[0])) == wanted


def _steam_entry(key, launcher, start_dir, name, icon, identifier, launch_options=""):
    return (0x00, key.encode(), [
        (0x02, b"appid", identifier),
        (0x01, b"AppName", name.encode()),
        (0x01, b"Exe", steam_quote_path(launcher).encode()),
        (0x01, b"StartDir", steam_start_dir(start_dir).encode()),
        (0x01, b"icon", str(icon).encode()),
        (0x01, b"ShortcutPath", b""),
        (0x01, b"LaunchOptions", str(launch_options).encode()),
        (0x02, b"IsHidden", 0),
        (0x02, b"AllowDesktopConfig", 1),
        (0x02, b"AllowOverlay", 1),
        (0x02, b"OpenVR", 0),
        (0x02, b"Devkit", 0),
        (0x01, b"DevkitGameID", b""),
        (0x02, b"DevkitOverrideAppID", 0),
        (0x02, b"LastPlayTime", 0),
        (0x01, b"FlatpakAppID", b""),
        (0x01, STEAM_OWNER_FIELD.encode(), STEAM_OWNER_TOKEN.encode()),
        (0x00, b"tags", []),
    ])


def steam_key(path):
    return os.path.normcase(os.path.realpath(str(path)))


def steam_roots():
    """Existing Steam clients only; never a whole-disk scan."""
    values = [os.environ.get("STEAM_DIR", "")]
    for relative in (".steam/steam", ".steam/root", ".local/share/Steam",
                     ".var/app/com.valvesoftware.Steam/data/Steam"):
        values.append(str(Path.home() / relative))
    found = []
    for value in values:
        if not value:
            continue
        try:
            resolved = Path(value).expanduser().resolve()
        except (OSError, RuntimeError):
            continue
        if resolved.is_dir() and resolved not in found:
            found.append(resolved)
    return found


def steam_accounts(root):
    userdata = child_case(root, "userdata")
    if not userdata.is_dir():
        return []
    return sorted(entry.name for entry in userdata.iterdir() if entry.is_dir() and entry.name.isdecimal())


def steam_libraries(roots=None):
    libraries = []
    for root in (steam_roots() if roots is None else roots):
        for account in steam_accounts(root):
            libraries.append(SteamLibrary(root, account))
    return libraries



def choose_steam_library(ui, roots=None, preferred=None):
    """Guided client/account choice; one detected library is preselected.

    preferred is the Steam client the selected game actually runs from. Its
    users are used directly, so a native installation never registers into a
    separate Flatpak or Snap client by accident.
    """
    libraries = steam_libraries(roots)
    if preferred is not None:
        wanted = steam_key(preferred)
        inside = [library for library in libraries if steam_key(library.root) == wanted]
        if len(inside) == 1:
            return inside[0]
        if inside:
            index = ui.choose("Choose the Steam user that should receive the WorldOverhaul shortcut.",
                              [library.label() for library in inside])
            return inside[index]
        ui.notice("The Steam installation for this game ({} ) has no signed-in user profile yet. "
                  "Sign in to that Steam client once, then run setup again to add the WorldOverhaul "
                  "shortcut.".format(preferred))
        return None
    if not libraries:
        if steam_roots() if roots is None else roots:
            ui.notice("A Steam folder was found, but it has no signed-in user profile yet. Sign in to Steam "
                      "once, then run setup again to add the WorldOverhaul shortcut.")
        return None
    if len(libraries) == 1:
        return libraries[0]
    index = ui.choose("Choose the Steam client and user that should receive the WorldOverhaul shortcut.",
                      [library.label() for library in libraries])
    return libraries[index]


def steam_state_file():
    base = Path(os.environ.get("XDG_STATE_HOME", str(Path.home() / ".local/state")))
    return base / "worldoverhaul" / "steam-integration.json"


def steam_backup_dir(state_file):
    return Path(state_file).parent / "steam-backups"



def load_steam_state(path):
    """Read the per-user ownership record.

    A missing file is simply empty. An unreadable or malformed file is reported
    instead of being treated as empty, because silently replacing it would drop
    the ownership records of every installation this user has.
    """
    path = Path(path)
    try:
        content = path.read_text(encoding="utf-8")
    except FileNotFoundError:
        return {"schemaVersion": 1, "entries": []}
    except OSError as error:
        raise SetupError("could not read the WorldOverhaul Steam state file {}: {}".format(path, error))
    try:
        document = json.loads(content)
    except ValueError:
        raise SetupError("the WorldOverhaul Steam state file is not valid JSON: " + str(path))
    if not isinstance(document, dict):
        raise SetupError("the WorldOverhaul Steam state file has an unexpected shape: " + str(path))
    entries = document.get("entries")
    if entries is not None and not isinstance(entries, list):
        raise SetupError("the WorldOverhaul Steam state file has an unexpected shape: " + str(path))
    return {"schemaVersion": 1,
            "entries": [entry for entry in entries or [] if isinstance(entry, dict)]}


def save_steam_state(path, state):
    _atomic_write(Path(path), json.dumps(state, indent=2, sort_keys=True).encode("utf-8"))


def _pending_journal(state_file):
    """The transaction's journal path, refusing to reuse a pending journal.

    A registration or removal that found an unfinished write would overwrite
    the journal that still describes it and lose the only record of what the
    interrupted transaction had already changed. The unfinished write has to be
    finished first, so this refuses instead of reusing the path.
    """
    journal = Path(str(state_file) + ".journal")
    if journal.exists() or journal.is_symlink():
        raise SetupError("An interrupted WorldOverhaul Steam write is still recorded in {}; nothing was "
                         "changed. Run setup again so it can be finished first.".format(journal))
    return journal


def _state_must_be(state_file, expected, activity):
    """Refuse when the ownership state no longer holds exactly `expected`.

    A transaction records the hash of the raw state it read before parsing it.
    Re-checking those raw bytes proves the document it is about to write still
    descends from that recorded pre-write hash, and keeps a state a third party
    changed in the meantime from being overwritten.
    """
    if _read_optional(state_file) != expected:
        raise SetupError("the WorldOverhaul Steam state file changed while WorldOverhaul was " + activity +
                         ". It was left as it is; the recorded state no longer matches what was read.")


def _steam_entry_state(root_key, account, launcher_key, name, identifier, catalogue, fields=None):
    return {"root": root_key, "account": account, "launcher": launcher_key, "name": name,
            "id": identifier, "catalogue": catalogue, "artwork": {},
            "fields": dict(fields) if fields else {}}


def _entry_text(fields, name):
    value = vdf_text(fields, name)
    return value.decode("utf-8", "replace") if value is not None else None


def _owned_entry(state, root_key, account, launcher_key=None):
    for entry in state["entries"]:
        if entry.get("root") == root_key and entry.get("account") == account:
            if launcher_key is None or entry.get("launcher") == launcher_key:
                return entry
    return None


def _record_state_entry(state, entry, owned=None):
    """Replace this installation's ownership record, or append a new one."""
    recorded = owned if owned is not None else _owned_entry(
        state, entry.get("root", ""), entry.get("account", ""), entry.get("launcher", ""))
    if recorded is not None:
        state["entries"][state["entries"].index(recorded)] = entry
    else:
        state["entries"].append(entry)


def _read_optional(path):
    """File bytes, or None when the path does not exist. Unreadable paths raise."""
    path = Path(path)
    try:
        return path.read_bytes()
    except FileNotFoundError:
        return None
    except IsADirectoryError:
        raise SetupError("expected a file at " + str(path))
    except OSError as error:
        raise SetupError("could not read {}: {}".format(path, error))


def _atomic_write(path, data):
    path = Path(path)
    if path.is_symlink():
        raise SetupError("Refusing to replace the linked file " + str(path))
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".worldoverhaul-new")
    with temporary.open("wb") as stream:
        stream.write(data)
        stream.flush()
        os.fsync(stream.fileno())
    os.replace(temporary, path)


def _file_hash(path):
    """Content hash of an existing file; None when it is absent.

    An unreadable file raises rather than looking absent, so callers never
    mistake a permission failure for a missing file.
    """
    try:
        return hashlib.sha256(Path(path).read_bytes()).hexdigest()
    except FileNotFoundError:
        return None
    except IsADirectoryError:
        raise SetupError("expected a file at " + str(path))
    except OSError as error:
        raise SetupError("could not read {}: {}".format(path, error))


def _backup(backup_dir, name, data):
    import datetime
    stamp = datetime.datetime.now().strftime("%Y%m%d%H%M%S%f")
    target = Path(backup_dir) / (name + "." + stamp + ".bak")
    _atomic_write(target, data)
    return target


def _remove_owned_file(path, expected):
    """Delete one file this transaction wrote, never through a link.

    Only a plain file that still holds exactly the content the transaction
    recorded is dropped; a link, a missing file and anything else are refused
    and left for review.
    """
    path = Path(path)
    if path.is_symlink():
        raise SetupError("Refusing to remove the linked Steam file " + str(path))
    if _file_hash(path) != expected:
        raise SetupError("the Steam file changed before it could be removed: " + str(path))
    path.unlink()



def register_steam_shortcut(library, launcher, start_dir, artwork_dir, state_file, restore_artwork=False,
                            launch_options=""):
    """Stage, back up, recheck and atomically write the owned shortcut.

    Every touched file - shortcuts.vdf, each installed artwork slot and the
    per-user state - is journaled with its pre-transaction hash and a backup, so
    an interrupted or partially failed write can be rolled back without touching
    anything a third party changed.
    """
    try:
        if not library.account:
            raise SetupError("Steam needs a signed-in user before WorldOverhaul can be added to the library.")
        launcher, start_dir = Path(launcher), Path(start_dir)
        if not launcher.is_file():
            raise SetupError("the installed launcher was not found at " + str(launcher))
        catalogue = library.catalogue()
        if catalogue.is_symlink():
            raise SetupError("Refusing to write through the linked Steam shortcut catalogue " + str(catalogue))
        raw = _read_optional(catalogue)
        if raw is not None and not raw:
            raise SteamVdfError("Binary Steam metadata is empty.")
        entries = parse_shortcuts(raw) if raw is not None else []
        catalogue_hash = hashlib.sha256(raw).hexdigest() if raw is not None else None
        state_file = Path(state_file)
        journal = _pending_journal(state_file)
        state_raw = _read_optional(state_file)
        state = load_steam_state(state_file)
        _state_must_be(state_file, state_raw, "reading its shortcut record")
        root_key, launcher_key = steam_key(library.root), steam_key(launcher)
        owned = _owned_entry(state, root_key, library.account, launcher_key)
        identifier = owned.get("id") if owned else None
        existing = None
        if identifier is not None:
            for entry in entries:
                fields = entry_fields(entry)
                stored = vdf_int(fields, "appid")
                if stored is None or unsigned_id(stored) != unsigned_id(identifier):
                    continue
                # Positive ownership: an entry that merely reuses our numeric id
                # is somebody else's shortcut. Refuse instead of overwriting it.
                if not _entry_launches_wrapper(fields, launcher):
                    value = _entry_text(fields, "Exe")
                    raise SetupError(
                        "Steam shortcut id {} is used by a different entry ({}). Nothing was changed; "
                        "remove or rename that shortcut in Steam and run setup again.".format(
                            unsigned_id(identifier), value if value else "no executable recorded"))
                existing = entry
                break
        if existing is None:
            # Adopt an entry only with positive ownership: our own installer
            # marker plus the exact launcher. A hand-made shortcut that merely
            # points at the launcher and carries our default name is not adopted.
            for entry in entries:
                fields = entry_fields(entry)
                if not _entry_launches_wrapper(fields, launcher):
                    continue
                if _entry_text(fields, STEAM_OWNER_FIELD) != STEAM_OWNER_TOKEN:
                    continue
                stored = vdf_int(fields, "appid")
                if stored is not None:
                    identifier = stored
                existing = entry
                break
        if identifier is None:
            identifier = allocate_steam_id(entries, launcher_key)
        name = STEAM_ENTRY_NAME
        if existing is not None:
            recorded = _entry_text(entry_fields(existing), "AppName")
            if recorded and recorded.strip():
                name = recorded
        icon = library.grid() / steam_artwork_name("icon", identifier)
        quoted = steam_quote_path(launcher)
        start_dir_text = steam_start_dir(start_dir)

        def preserve(field, ours):
            # Steam's per-shortcut fields are the player's too. Only a value that
            # still matches what this installer last wrote is ours to replace;
            # anything else is a user edit and stays untouched.
            if existing is None:
                return ours
            current = _entry_text(entry_fields(existing), field)
            if current is None or current == ours:
                return ours
            last = (owned or {}).get("fields", {}).get(field, "")
            if last and current == last:
                return ours
            return current

        icon_text = preserve("icon", str(icon))
        options_text = preserve("LaunchOptions", launch_options) if launch_options else ""
        start_text = preserve("StartDir", start_dir_text)
        if existing is not None:
            fields = entry_fields(existing)
            vdf_put(fields, "appid", 0x02, identifier)
            vdf_put(fields, "AppName", 0x01, name.encode())
            vdf_put(fields, "Exe", 0x01, quoted.encode())
            vdf_put(fields, "StartDir", 0x01, start_text.encode())
            vdf_put(fields, "icon", 0x01, icon_text.encode())
            if options_text:
                vdf_put(fields, "LaunchOptions", 0x01, options_text.encode())
        else:
            entries.append(_steam_entry(_next_index(entries), launcher, start_dir, name, icon_text,
                                        identifier, options_text))
        payload = serialize_shortcuts(entries)
        target_hash = hashlib.sha256(payload).hexdigest()
        catalogue_change = catalogue_hash != target_hash
        artwork, missing = [], []
        for slot in STEAM_ARTWORK:
            source = _artwork_source(artwork_dir, slot)
            if source is None:
                missing.append(slot)
                continue
            destination = library.grid() / steam_artwork_name(slot, identifier, source.suffix.lower())
            if destination.is_symlink():
                raise SetupError("Refusing to replace the linked Steam artwork file " + str(destination))
            data = source.read_bytes()
            source_hash = hashlib.sha256(data).hexdigest()
            previous = _file_hash(destination)
            recorded = (owned.get("artwork", {}) or {}).get(destination.name, "") if owned else ""
            if previous is None:
                write = True
            elif previous == source_hash:
                write = False
            elif recorded and recorded == previous:
                write = True
            else:
                write = restore_artwork
            artwork.append({"destination": destination, "data": data, "hash": source_hash,
                            "previous": previous, "write": write})
        if missing:
            raise SetupError(
                "the bundled Steam artwork is incomplete (missing {}). The installation is complete, but the "
                "Steam shortcut was not added. Reinstall WorldOverhaul to repair its artwork.".format(", ".join(missing)))
        entry = _steam_entry_state(root_key, library.account, launcher_key, name, identifier, target_hash,
                                   {"AppName": name, "Exe": quoted, "StartDir": start_dir_text,
                                    # What this installer means to own, never the value
                                    # that was preserved: adopting a user value as ours
                                    # would let the next update replace it.
                                    "icon": str(icon), "LaunchOptions": launch_options})
        entry["artwork"] = {name_: value for name_, value in (owned or {}).get("artwork", {}).items()
                            if _safe_artwork_name(name_)}
        for plan in artwork:
            if plan["write"] or plan["previous"] == plan["hash"]:
                entry["artwork"][plan["destination"].name] = plan["hash"]
        if not catalogue_change and not any(plan["write"] for plan in artwork):
            _state_must_be(state_file, state_raw, "updating its shortcut record")
            _record_state_entry(state, entry, owned)
            save_steam_state(state_file, state)
            return SteamOutcome(True, "The WorldOverhaul Steam shortcut was already up to date.")
        backups = steam_backup_dir(state_file)
        records = []
        if catalogue_change:
            backup = str(_backup(backups, catalogue.name, raw)) if raw is not None else None
            records.append({"path": str(catalogue), "previous": catalogue_hash, "target": target_hash,
                            "backup": backup})
        for plan in artwork:
            if not plan["write"]:
                continue
            backup = None
            if plan["previous"] is not None:
                backup = str(_backup(backups, plan["destination"].name, plan["destination"].read_bytes()))
            records.append({"path": str(plan["destination"]), "previous": plan["previous"],
                            "target": plan["hash"], "backup": backup})
        # The per-user ownership state is a transaction participant too: its
        # merged document, its own pre-write hash and a backup are journaled, so
        # an interrupted write finishes or rolls the record back with exactly the
        # same hash discipline as Steam's own files. Without this a third party's
        # edit to the recorded entry would be silently overwritten on recovery.
        previous_state = state_raw
        _state_must_be(state_file, previous_state, "preparing its shortcut")
        merged_state = {"schemaVersion": 1, "entries": list(state["entries"])}
        _record_state_entry(merged_state, entry)
        merged = json.dumps(merged_state, indent=2, sort_keys=True).encode("utf-8")
        state_record = {"previous": hashlib.sha256(previous_state).hexdigest() if previous_state is not None else None,
                        "backup": str(_backup(backups, state_file.name, previous_state)) if previous_state is not None else None,
                        "document": merged_state}
        document = {"schema": 2, "operation": "register", "state": str(state_file), "entry": entry,
                    "stateRecord": state_record, "files": records}
        _atomic_write(journal, json.dumps(document, indent=2).encode("utf-8"))
        try:
            # Precommit recheck: the selected client must still be closed and every
            # touched file must still hold exactly the content this update read.
            if not steam_confirmed_closed(library.root):
                raise SetupError("Steam is running, or could not be checked, while WorldOverhaul was preparing "
                                 "its shortcut. Nothing was written; close Steam and run setup again.")
            for record in records:
                if _file_hash(record["path"]) != record["previous"]:
                    raise SetupError("Steam changed {} while WorldOverhaul was updating it. Nothing was "
                                     "written.".format(Path(record["path"]).name))
            if catalogue_change:
                _atomic_write(catalogue, payload)
            for plan in artwork:
                if plan["write"]:
                    _atomic_write(plan["destination"], plan["data"])
            for record in records:
                if _file_hash(record["path"]) != record["target"]:
                    raise SetupError("the written Steam files did not verify")
            written = parse_shortcuts(catalogue.read_bytes()) if catalogue.is_file() else []
            if not any(vdf_int(entry_fields(item), "appid") is not None
                       and unsigned_id(vdf_int(entry_fields(item), "appid")) == unsigned_id(identifier)
                       for item in written):
                raise SetupError("the written catalogue is missing the WorldOverhaul shortcut")
        except (OSError, SetupError) as error:
            recovery = recover_steam_write(journal, expected_state=state_file, allowed_root=library.root)
            detail = ""
            if not recovery.ok:
                detail = "\nThe Steam files could not be rolled back automatically: " + recovery.message
            elif recovery.changed:
                detail = "\nThe partially written Steam changes were rolled back; the library is unchanged."
            raise SetupError(str(error) + detail)
        if not steam_confirmed_closed(library.root):
            raise SetupError("Steam started, or could not be checked, while WorldOverhaul was adding its "
                             "shortcut. The Steam files were written but the WorldOverhaul record was not; "
                             "close Steam and run setup again so the interrupted write can be finished.")
        _state_must_be(state_file, previous_state, "adding its shortcut")
        _atomic_write(state_file, merged)
        if _file_hash(state_file) != hashlib.sha256(merged).hexdigest():
            raise SetupError("the WorldOverhaul Steam state file did not verify")
        try:
            journal.unlink()
        except OSError:
            pass
        return SteamOutcome(True, "WorldOverhaul was added to the selected Steam library.", True)
    except (OSError, SetupError, SteamVdfError) as error:
        return SteamOutcome(False, str(error))



def remove_steam_shortcut(library, state_file, launcher=None):
    """Remove only a positively identified, still-owned shortcut and its artwork.

    The removal is journaled exactly like a registration: every file it rewrites
    or drops is recorded with its pre-removal hash and a backup, and the per-user
    ownership state is a journaled participant too, so an interrupted removal can
    be finished or rolled back without touching anything a third party changed.
    A removal may record a file without a target - it is then meant to be absent -
    which a registration journal is never allowed to do.
    """
    try:
        if not library.account:
            raise SetupError("Steam needs a signed-in user before WorldOverhaul can be removed.")
        state_file = Path(state_file)
        journal = _pending_journal(state_file)
        state_raw = _read_optional(state_file)
        state = load_steam_state(state_file)
        _state_must_be(state_file, state_raw, "reading its shortcut record")
        root_key = steam_key(library.root)
        launcher_key = steam_key(launcher) if launcher else None
        owned = _owned_entry(state, root_key, library.account, launcher_key)
        if owned is None:
            return SteamOutcome(True, "No WorldOverhaul Steam shortcut is recorded for this Steam user.")
        if not steam_confirmed_closed(library.root):
            return SteamOutcome(False, "Steam is running, or could not be checked, so the WorldOverhaul Steam "
                                       "shortcut was not removed. Close Steam and run removal again.")
        catalogue = library.catalogue()
        backups = steam_backup_dir(state_file)
        payload, records = None, []
        # An unreadable catalogue is never read as an absent one: it may still
        # hold our shortcut, so the failure is reported instead of half-removing
        # this installation.
        raw = _read_optional(catalogue)
        if raw is not None:
            if catalogue.is_symlink():
                raise SetupError("Refusing to rewrite the linked Steam shortcut catalogue " + str(catalogue))
            entries = parse_shortcuts(raw)
            entry = next((item for item in entries if vdf_int(entry_fields(item), "appid") is not None
                          and unsigned_id(vdf_int(entry_fields(item), "appid")) == unsigned_id(owned.get("id", 0))), None)
            if entry is not None:
                if not _entry_launches_wrapper(entry_fields(entry), Path(str(owned.get("launcher", "")))):
                    return SteamOutcome(True, "The Steam shortcut was changed by the user and was left in place.")
                payload = serialize_shortcuts([item for item in entries if item is not entry])
                records.append({"path": catalogue, "previous": hashlib.sha256(raw).hexdigest(),
                                "target": hashlib.sha256(payload).hexdigest(),
                                "backup": str(_backup(backups, catalogue.name, raw))})
        for name, recorded in dict(owned.get("artwork", {})).items():
            if not _safe_artwork_name(name):
                continue
            art = library.grid() / name
            if art.is_symlink():
                continue
            # Only artwork that still holds exactly the content this installer
            # recorded is ours to drop; a link, a foreign file and a file that
            # cannot be read are all left alone.
            data = _read_optional(art)
            if data is None or hashlib.sha256(data).hexdigest() != recorded:
                continue
            records.append({"path": art, "previous": hashlib.sha256(data).hexdigest(), "target": None,
                            "backup": str(_backup(backups, art.name, data))})
        # The per-user ownership record is a transaction participant too: the
        # post-removal document, its own pre-write hash and a backup are
        # journaled, so an interrupted removal finishes or rolls that record
        # back with the same hash discipline as Steam's own files.
        previous_state = state_raw
        _state_must_be(state_file, previous_state, "preparing the removal")
        merged_state = {"schemaVersion": 1,
                        "entries": [item for item in state["entries"] if item is not owned]}
        merged = json.dumps(merged_state, indent=2, sort_keys=True).encode("utf-8")
        state_record = {"previous": hashlib.sha256(previous_state).hexdigest() if previous_state is not None else None,
                        "backup": str(_backup(backups, state_file.name, previous_state)) if previous_state is not None else None,
                        "document": merged_state}
        document = {"schema": 2, "operation": "remove", "state": str(state_file), "entry": owned,
                    "stateRecord": state_record,
                    "files": [{"path": str(record["path"]), "previous": record["previous"],
                               "target": record["target"], "backup": record["backup"]} for record in records]}
        _atomic_write(journal, json.dumps(document, indent=2).encode("utf-8"))
        try:
            # Precommit recheck: the selected client must still be closed, every
            # file this removal will drop or rewrite must still hold exactly the
            # content it read, and nobody may have changed the ownership state.
            if not steam_confirmed_closed(library.root):
                raise SetupError("Steam started, or could not be checked, while WorldOverhaul was removing "
                                 "its shortcut. Nothing was removed; close Steam and run removal again.")
            for record in records:
                if _file_hash(record["path"]) != record["previous"]:
                    raise SetupError("Steam changed {} while WorldOverhaul was removing it. Nothing was "
                                     "removed.".format(record["path"].name))
            if _read_optional(state_file) != previous_state:
                raise SetupError("the WorldOverhaul Steam state file changed while WorldOverhaul was removing "
                                 "its shortcut. Nothing was removed.")
            if payload is not None:
                _atomic_write(catalogue, payload)
            for record in records:
                if record["target"] is None:
                    _remove_owned_file(record["path"], record["previous"])
            for record in records:
                if _file_hash(record["path"]) != record["target"]:
                    raise SetupError("the removed Steam files did not verify")
            written = parse_shortcuts(catalogue.read_bytes()) if catalogue.is_file() else []
            if any(vdf_int(entry_fields(item), "appid") is not None
                   and unsigned_id(vdf_int(entry_fields(item), "appid")) == unsigned_id(owned.get("id", 0))
                   for item in written):
                raise SetupError("the WorldOverhaul shortcut is still present after removal")
        except (OSError, SetupError) as error:
            recovery = recover_steam_write(journal, expected_state=state_file, allowed_root=library.root)
            detail = ""
            if not recovery.ok:
                detail = ("\nThe Steam files could not be returned to their previous state automatically: "
                          + recovery.message)
            elif recovery.changed:
                detail = "\nThe partially removed Steam changes were rolled back; the library is unchanged."
            raise SetupError(str(error) + detail)
        if not steam_confirmed_closed(library.root):
            raise SetupError("Steam started, or could not be checked, while WorldOverhaul was removing its "
                             "shortcut. The Steam files were changed but the WorldOverhaul record was not; "
                             "close Steam and run removal again so the interrupted write can be finished.")
        _state_must_be(state_file, previous_state, "removing its shortcut")
        _atomic_write(state_file, merged)
        if _file_hash(state_file) != hashlib.sha256(merged).hexdigest():
            raise SetupError("the WorldOverhaul Steam state file did not verify")
        try:
            journal.unlink()
        except OSError:
            pass
        return SteamOutcome(True, "WorldOverhaul was removed from Steam." if records else
                            "The WorldOverhaul Steam record was cleared; nothing was left to remove.",
                            bool(records))
    except (OSError, SetupError, SteamVdfError) as error:
        return SteamOutcome(False, str(error))



def _within_path(path, root):
    try:
        return os.path.commonpath([os.path.realpath(str(path)), os.path.realpath(str(root))]) == os.path.realpath(str(root))
    except (OSError, ValueError):
        return False



def _sha256_text(value):
    """Exactly the lowercase content hash this helper records, or nothing."""
    return isinstance(value, str) and re.fullmatch(r"[0-9a-f]{64}", value) is not None


def _validate_steam_path(path, kind, allowed_root, account):
    """Bound one path a recovery journal may name to the selected client.

    Only the client's own userdata entry is legal: shortcuts.vdf below
    <root>/userdata/<account>/config, and plain grid artwork below that config's
    grid directory. A journal naming anything else is refused rather than
    followed.
    """
    if kind == "catalogue":
        if path.parent.name != "config":
            raise SetupError("The interrupted write names an unexpected Steam file; it was left untouched for review.")
        owner = path.parent.parent
    else:
        if path.parent.name != "grid" or path.parent.parent.name != "config":
            raise SetupError("The interrupted write names an unexpected Steam file; it was left untouched for review.")
        owner = path.parent.parent.parent
    if not owner.name.isdecimal():
        raise SetupError("The interrupted write names a Steam user that does not exist; it was left untouched for review.")
    if account is not None and owner.name != str(account):
        raise SetupError("The interrupted write names a file outside the Steam user it recorded; "
                         "it was left untouched for review.")
    if allowed_root is not None and not _within_path(path, allowed_root):
        raise SetupError("The interrupted write names a Steam file outside the selected client; "
                         "it was left untouched for review.")


def _journal_records(document, expected_state, allowed_root):
    """Validated (state path, Steam file records, ownership-state snapshot, operation).

    The state file must be this invocation's, the catalogue must be a real user
    shortcuts.vdf below the selected root, and every artwork path must be a plain
    Steam grid filename in the same user's grid directory. Links are refused so a
    journal can never redirect a write through one. Only a removal journal
    may name a file without a target, and only for artwork: a registration
    journal can never name a file it would leave absent, so it cannot delete
    anything.
    """
    operation = document.get("operation", "register")
    if operation not in ("register", "remove"):
        raise SetupError("The interrupted write records an unknown operation; it was left untouched for review.")
    state_path = Path(str(document.get("state", "")))
    if state_path.name != Path(steam_state_file()).name:
        raise SetupError("The interrupted write names an unexpected WorldOverhaul state file; "
                         "it was left untouched for review.")
    if expected_state is not None and steam_key(state_path) != steam_key(expected_state):
        raise SetupError("The interrupted write names a different WorldOverhaul state file; "
                         "it was left untouched for review.")
    if state_path.is_symlink():
        raise SetupError("The interrupted write names a linked WorldOverhaul state file; "
                         "it was left untouched for review.")
    entry = document.get("entry")
    account = entry.get("account") if isinstance(entry, dict) else None
    if isinstance(document.get("files"), list):
        # Current journal: one record per touched file (catalogue and artwork).
        records = [item for item in document["files"] if isinstance(item, dict)]
        snapshot = document.get("stateRecord")
    else:
        catalogue = document.get("catalogue")
        if isinstance(catalogue, dict):
            records = [catalogue] + [item for item in document.get("artwork", []) if isinstance(item, dict)]
        else:
            # Journal written by an earlier helper: the catalogue and its hashes
            # lived at the top level and no pre-write backups were recorded.
            records = [{"path": catalogue, "previous": document.get("previous"),
                        "target": document.get("target"), "backup": None}]
            records += [item for item in document.get("artwork", []) if isinstance(item, dict)]
        snapshot = None
    files = []
    for item in records:
        target = item.get("path")
        path = Path(str(target)) if target else None
        if path is None or not path.name:
            raise SetupError("The interrupted write names no file; it was left untouched for review.")
        if path.name == "shortcuts.vdf":
            kind = "catalogue"
        elif _safe_artwork_name(path.name):
            kind = "artwork"
        else:
            raise SetupError("The interrupted write names an unexpected Steam file; it was left untouched for review.")
        if path.is_symlink():
            raise SetupError("The interrupted write names a linked Steam file; it was left untouched for review.")
        _validate_steam_path(path, kind, allowed_root, account)
        previous = item.get("previous") or None
        expected = item.get("target") or None
        if (previous is not None and not _sha256_text(previous)) or (expected is not None and not _sha256_text(expected)):
            raise SetupError("The interrupted write records unusable file hashes; it was left untouched for review.")
        if expected is None and (operation != "remove" or kind != "artwork" or previous is None):
            # A record without a target asks for the file to be absent. Only a
            # removal may ask for that, and only for artwork it still owns, so a
            # journal can never delete the user's catalogue or a foreign file.
            raise SetupError("The interrupted write records no target for {}; it was left untouched for "
                             "review.".format(path.name))
        files.append({"path": path, "kind": kind, "previous": previous,
                      "target": expected, "backup": item.get("backup") or None})
    if not files and operation != "remove":
        raise SetupError("The interrupted write journal is empty; it was left untouched for review.")
    return state_path, files, snapshot, operation


def _state_snapshot_record(snapshot, state_path):
    """Validated recovery record for the journaled per-user ownership state."""
    if not isinstance(snapshot, dict):
        raise SetupError("The interrupted Steam write journal has an unusable ownership-state snapshot; "
                         "it was left untouched for review.")
    previous = snapshot.get("previous") or None
    if previous is not None and not _sha256_text(previous):
        raise SetupError("The interrupted write records unusable state hashes; it was left untouched for review.")
    merged = snapshot.get("document")
    if not isinstance(merged, dict) or not isinstance(merged.get("entries"), list):
        raise SetupError("The interrupted Steam write journal records no usable ownership state; "
                         "it was left untouched for review.")
    content = json.dumps(merged, indent=2, sort_keys=True).encode("utf-8")
    return {"path": state_path, "kind": "state", "previous": previous,
            "target": hashlib.sha256(content).hexdigest(), "backup": snapshot.get("backup") or None,
            "content": content}


def recover_steam_write(journal, expected_state=None, allowed_root=None):
    """Finish or roll back an interrupted registration or removal.

    A file is only touched while its content is exactly the pre-transaction hash
    the journal recorded or the target hash this helper wrote. A removal may
    record a file with no target: that file is meant to be absent, and a
    registration can never record one. Anything else - including a file somebody
    else deleted - leaves the whole journal in place for review. Every
    replacement backup is validated before the first write, so a rollback can
    never restore only part of the transaction, and the client is re-checked as
    closed and inspectable immediately before any replacement.

    A journal without a verifiable ownership-state snapshot is refused outright:
    an entry whose pre-write hash cannot be checked must never be merged, so
    nothing is written and the journal is kept for review.
    """
    path = Path(journal)
    try:
        content = path.read_text(encoding="utf-8")
    except FileNotFoundError:
        return SteamOutcome(True, "No interrupted Steam write to recover.")
    except OSError as error:
        return SteamOutcome(False, "The interrupted Steam write could not be read: " + str(error))
    try:
        document = json.loads(content)
        if not isinstance(document, dict):
            raise SetupError("The interrupted Steam write journal is not a record; it was left untouched for review.")
        state_path, files, snapshot, operation = _journal_records(document, expected_state, allowed_root)
        if snapshot is None:
            raise SetupError("The interrupted Steam write journal records no verifiable ownership-state "
                             "snapshot, so its entry cannot be merged safely; nothing was written and the "
                             "journal was left for review.")
        state_record = _state_snapshot_record(snapshot, state_path)
        records = list(files) + [state_record]
        steam_count = len(files)
        if allowed_root is not None and not steam_confirmed_closed(allowed_root):
            return SteamOutcome(False, "Steam is running, or could not be inspected, so the interrupted "
                                       "WorldOverhaul Steam write was left for review.")
        current = [_file_hash(record["path"]) for record in records]
        for value, record in zip(current, records):
            if value is None:
                if record["previous"] is not None and record["target"] is not None:
                    return SteamOutcome(False, "A Steam file the interrupted write had recorded was deleted by "
                                               "somebody else ({}); the journal was left untouched for "
                                               "review.".format(record["path"].name))
            elif value not in (record["previous"], record["target"]):
                return SteamOutcome(False, "Steam's files changed after an interrupted write; they were left "
                                           "untouched for review.")
        complete = all(value == record["target"] for value, record in zip(current[:steam_count], files))
        actions = []
        if complete:
            # Every recorded Steam file holds our own write. Finish the recorded
            # ownership state unless it already holds exactly that document.
            if current[steam_count] != state_record["target"]:
                actions.append((state_record, state_record["content"]))
        else:
            for value, record in zip(current, records):
                if value == record["previous"]:
                    continue
                if record["previous"] is None:
                    # We created this file: undo it by removing it again.
                    actions.append((record, None))
                    continue
                backup = Path(record["backup"]) if record["backup"] else None
                if backup is None or backup.is_symlink() or _file_hash(backup) != record["previous"]:
                    return SteamOutcome(False, "The pre-write backup for {} is missing; the journal was left "
                                               "untouched for review.".format(record["path"].name))
                actions.append((record, backup.read_bytes()))
        # Recheck right before the first write: the client must still be closed,
        # and nothing may have changed while the backups were validated.
        if allowed_root is not None and not steam_confirmed_closed(allowed_root):
            return SteamOutcome(False, "Steam started, or could not be inspected, while the interrupted "
                                       "WorldOverhaul Steam write was being recovered; nothing was written and "
                                       "it was left for review.")
        if [_file_hash(record["path"]) for record in records] != current:
            return SteamOutcome(False, "Steam's files changed while the interrupted write was being recovered; "
                                       "they were left untouched for review.")
        for record, data in actions:
            if data is None:
                if record["target"] is not None and _file_hash(record["path"]) == record["target"]:
                    record["path"].unlink()
            else:
                _atomic_write(record["path"], data)
        path.unlink()
        if complete:
            return SteamOutcome(True, "Finished an interrupted Steam {}.".format(
                "registration" if operation == "register" else "removal"), True)
        return SteamOutcome(True, "An interrupted Steam write was rolled back; the library was left unchanged.", True)
    except OSError as error:
        return SteamOutcome(False, "The interrupted Steam write could not be finished: " + str(error))
    except (ValueError, SetupError) as error:
        return SteamOutcome(False, str(error))


class SteamProcesses(list):
    """Confirmed selected-client pids, plus how many processes were unreadable.

    A caller that decides whether Steam is closed has to treat an uninspectable
    process as unknown rather than as absent, so the count is carried alongside
    the pids instead of being dropped.
    """

    def __init__(self, pids=(), uninspectable=0):
        super().__init__(pids)
        self.uninspectable = uninspectable


def _steam_client_image(root, image):
    """True when image is one of the selected client's own programs.

    Both paths are resolved first, so a client reached through a link (for
    example ~/.steam/steam) still matches, while a game installed below the same
    root - <root>/steamapps/common/... - never does.
    """
    try:
        relative = Path(image).resolve().relative_to(Path(root).resolve()).as_posix()
    except (OSError, ValueError):
        return False
    return relative in STEAM_CLIENT_PROGRAMS


def _steam_process_matches(root, image, arguments):
    """True only for the selected Steam client's own process.

    The image must be one of the client's own programs below the selected root.
    A game installed under that root, a Wine process, our own launcher and an
    arbitrary command line that merely mentions the root are never matched.
    """
    if _steam_client_image(root, image):
        return True
    text = str(root).replace("\\", "/").lower()
    name = image.replace("\\", "/").rsplit("/", 1)[-1].lower()
    if ".var/app/com.valvesoftware.steam" in text:
        # Flatpak runs the client inside its own sandbox, so its own front-end is
        # the only host process that names this installation. Live behavior of
        # this route is still unverified.
        return name == "flatpak" and any(argument == b"com.valvesoftware.Steam" for argument in arguments)
    if "snap/steam" in text:
        return name == "snap" and arguments[:2] == [b"run", b"steam"]
    return False


def _named_steam_identity(pid):
    """Read only UID, process name, state and start time; no exe access needed."""
    base = Path('/proc') / str(pid)
    try:
        uid = base.stat().st_uid
        if uid != os.getuid():
            return None
        text = (base / 'stat').read_text(encoding='utf-8', errors='replace')
        end = text.rindex(')')
        name = text[text.index('(') + 1:end]
        fields = text[end + 1:].split()
        if name != 'steam' or fields[0] in ('Z', 'X', 'x'):
            return None
        return (uid, int(fields[19]))
    except (OSError, ValueError, IndexError):
        # An unrelated unreadable process is not evidence of a running Steam.
        return None


def steam_processes(root):
    """Live processes named steam owned by this user, across client installs."""
    if not sys.platform.startswith("linux") or not hasattr(os, "getuid"):
        return SteamProcesses()
    return SteamProcesses(int(name) for name in os.listdir('/proc')
                          if name.isdecimal() and _named_steam_identity(int(name)) is not None)


def steam_confirmed_closed(root):
    """No live steam process remains for the current user."""
    return not steam_processes(root)


def steam_launch_command(root):
    """The remembered native, Flatpak or Snap launch route for one Steam root."""
    root = Path(root)
    root_text = str(root).replace("\\", "/").lower()
    if ".var/app/com.valvesoftware.steam" in root_text:
        return ["flatpak", "run", "com.valvesoftware.Steam"] if shutil.which("flatpak") else None
    if "snap/steam" in root_text:
        return ["snap", "run", "steam"] if shutil.which("snap") else None
    for candidate in (root / "steam.sh", root / "steam"):
        if candidate.is_file():
            return [str(candidate)]
    found = shutil.which("steam")
    return [found] if found else None



def steam_ready(library):
    """The selected client's process is running.

    A running process, or a profile directory left over from an earlier session,
    does not prove that Steam finished signing in, so callers confirm that with
    the user instead of claiming it.
    """
    return bool(steam_processes(library.root))



def _confirm_steam_ready(library, ui, prefix):
    if ui.yes(prefix + " Wait for Steam to finish loading and signing in, then continue. WorldOverhaul's "
                       "launcher is only started after Steam is ready.", True):
        return SteamLaunchOutcome(True, True, prefix + " Steam is running.")
    return SteamLaunchOutcome(True, False,
                              "Steam's sign-in was not confirmed. Sign in to Steam, then start WorldOverhaul "
                              "from its shortcut.")


def restart_steam(library, ui, timeout=60, interval=1.0):
    """Start the remembered Steam client again, then confirm it is usable."""
    if steam_ready(library):
        return _confirm_steam_ready(library, ui, "Steam is already running.")
    command = steam_launch_command(library.root)
    if not command:
        return SteamLaunchOutcome(False, False,
                                  "Steam's launcher could not be found for " + str(library.root) +
                                  ". Start Steam yourself, sign in, then start WorldOverhaul.")
    try:
        subprocess.Popen(command, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                         stderr=subprocess.DEVNULL, start_new_session=True)
    except OSError as error:
        return SteamLaunchOutcome(False, False,
                                  "Steam could not be started (" + str(error) + "). Start Steam yourself, sign in, then start WorldOverhaul.")
    deadline = time.monotonic() + max(0, timeout)
    while time.monotonic() < deadline:
        if steam_ready(library):
            return _confirm_steam_ready(library, ui, "Steam was started.")
        time.sleep(interval)
    return SteamLaunchOutcome(False, False,
                              "Steam was started, but its process did not appear. Retry starting Steam, or sign in "
                              "manually and start WorldOverhaul from its shortcut.")


def _steam_alive(pid):
    try:
        os.kill(pid, 0)
    except OSError:
        return False
    return True



def steam_shutdown_command(root):
    """The selected native, Flatpak or Snap client's own graceful shutdown route."""
    command = steam_launch_command(root)
    return list(command) + ["-shutdown"] if command else None


def request_steam_shutdown(root):
    """Ask the selected client to shut itself down; a bounded wait follows."""
    if not sys.platform.startswith("linux") or not hasattr(os, "getuid"):
        return False
    command = steam_shutdown_command(root)
    if not command:
        return False
    try:
        subprocess.Popen(command, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                         stderr=subprocess.DEVNULL, start_new_session=True)
        return True
    except OSError:
        return False


def _process_identity(root, pid):
    """Identity of one pid when it is this user's selected Steam client.

    Returns (uid, start time, image) for a positively identified client, None
    when the pid is gone or is something else, and the string "unknown" when the
    process exists but cannot be inspected. A caller must treat "unknown" as a
    possible client: an unreadable process is never evidence that Steam is
    closed, while a process that has simply exited is.
    """
    if not sys.platform.startswith("linux") or not hasattr(os, "getuid"):
        return None
    base = "/proc/" + str(pid)
    try:
        if os.stat(base).st_uid != os.getuid():
            return None
        with open(base + "/stat", "r", encoding="utf-8", errors="replace") as stream:
            text = stream.read()
        image = os.readlink(base + "/exe")
        arguments = (Path(base) / "cmdline").read_bytes().split(b"\0")
    except FileNotFoundError:
        return None
    except OSError:
        return "unknown"
    try:
        # Field 22, the start time in clock ticks, is fixed when the process is
        # created: re-reading it after a pidfd is opened proves the handle still
        # refers to this process and not to a recycled pid.
        start_time = int(text[text.rindex(")") + 1:].split()[19])
    except (ValueError, IndexError):
        return "unknown"
    if not _steam_process_matches(root, image, arguments):
        return None
    return (os.getuid(), start_time, image)


def _forceable_steam_pids(root, pids):
    """Only offer Force when a named client can be bound to a verified pidfd."""
    opener = getattr(os, 'pidfd_open', None)
    if opener is None or getattr(signal, 'pidfd_send_signal', None) is None:
        return []
    found = []
    for pid in pids:
        named = _named_steam_identity(pid)
        identity = _process_identity(root, pid)
        if named is None or not isinstance(identity, tuple):
            continue
        try:
            fd = opener(pid)
        except OSError:
            continue
        try:
            if _named_steam_identity(pid) == named and _process_identity(root, pid) == identity:
                found.append(pid)
        finally:
            os.close(fd)
    return found


def _signal_process(root, pid, sig):
    """Signal one verified process through a pidfd handle.

    The handle refers to the exact process that was verified, so a reused pid can
    never receive the signal instead. The identity is re-read after the handle is
    opened, which refuses a pid that was recycled in between. When no pidfd can be
    opened and re-verified, nothing is signalled: there is no raw os.kill
    fallback.
    """
    opener = getattr(os, "pidfd_open", None)
    sender = getattr(signal, "pidfd_send_signal", None)
    if opener is None or sender is None:
        return False
    named = _named_steam_identity(pid)
    identity = _process_identity(root, pid)
    if named is None or not isinstance(identity, tuple):
        return False
    try:
        pidfd = opener(pid)
    except OSError:
        return False
    try:
        if _named_steam_identity(pid) != named or _process_identity(root, pid) != identity:
            return False
        sender(pidfd, sig)
        return True
    except OSError:
        return False
    finally:
        try:
            os.close(pidfd)
        except OSError:
            pass


def force_close_steam(root, pids):
    """Explicit force close; every pid is re-verified before it is signalled.

    Returns the pids that were actually signalled, which is empty when the
    process identity could not be bound to a pidfd handle.
    """
    signalled = []
    for pid in pids:
        if _signal_process(root, pid, signal.SIGKILL):
            signalled.append(pid)
    return signalled


def wait_steam_exit(pids, timeout):
    deadline = time.monotonic() + timeout
    while True:
        if not any(_steam_alive(pid) for pid in pids):
            return True
        if time.monotonic() >= deadline:
            return False
        time.sleep(0.5)


def _wait_steam_gone(root, timeout):
    """Poll the selected client until it is closed or the whole timeout expires.

    Re-enumerate on every pass so exited and replacement processes are handled.
    Only live processes named steam for the current user count as running.
    """
    deadline = time.monotonic() + max(0, timeout)
    while True:
        try:
            if steam_confirmed_closed(root):
                return True
        except (OSError, SetupError):
            pass  # Unknown is not closed; allow the remaining shutdown time.
        remaining = deadline - time.monotonic()
        if remaining <= 0:
            return False
        time.sleep(min(0.5, remaining))




def ensure_steam_closed(library, ui):
    """Bounded close: the client's own -shutdown and a bounded wait first, then
    the explicit guided Force choice.

    Nothing is signalled without the user choosing Force, and the normal and
    retry paths never signal at all. A forced close goes only to a pidfd that was
    re-verified against the exact process it was opened for; when that cannot be
    established the close is refused instead of guessed at with a raw signal.
    """
    listing = steam_processes(library.root)
    if not listing and not getattr(listing, "uninspectable", 0):
        return SteamCloseOutcome(True, False, False)
    emit("Waiting up to 30 seconds for Steam to close before updating its shortcut list...")
    if listing:
        request_steam_shutdown(library.root)
    if _wait_steam_gone(library.root, 30):
        emit("Steam closed cleanly.")
        return SteamCloseOutcome(True, True, False)
    while True:
        listing = steam_processes(library.root)
        if not listing:
            return SteamCloseOutcome(True, True, False)
        forceable = _forceable_steam_pids(library.root, listing)
        emit("Steam still running; PIDs: {}. Force-close eligible PIDs: {}.".format(
            ', '.join(map(str, listing)), ', '.join(map(str, forceable)) or 'none'))
        choices = ["Wait another 30 seconds"]
        if forceable:
            choices.append("Force close Steam")
        choices.append("Skip Steam integration")
        message = "Steam is still running. Close Steam manually or wait again."
        if forceable:
            message += "\nForce close stops the identified Steam process and can interrupt downloads or games."
        else:
            message += "\nForce close is unavailable because setup cannot safely verify and signal a Steam PID."
        choice = choices[ui.choose(message, choices)]
        # Steam can exit while the dialog is open. Do not send a shutdown
        # command again or attempt to signal stale/reused PIDs.
        if steam_confirmed_closed(library.root):
            return SteamCloseOutcome(True, True, False)
        if choice == "Wait another 30 seconds":
            emit("Waiting up to another 30 seconds for Steam to close...")
            if _wait_steam_gone(library.root, 30):
                return SteamCloseOutcome(True, True, False)
        elif choice == "Force close Steam":
            force_close_steam(library.root, forceable)
            if _wait_steam_gone(library.root, 20):
                return SteamCloseOutcome(True, True, False)
        else:
            return SteamCloseOutcome(False, True, True)




def integrate_steam(library, launcher, runtime, ui, state_file):
    """Register after a successful install, then restart Steam before any launch.

    A close is attempted on every path that reaches this function, so the
    selected client is started again before the caller is allowed to run
    WorldOverhaul - including when the user skipped the integration or the
    registration failed.
    """
    try:
        closed = ensure_steam_closed(library, ui)
        if closed:
            recovery = recover_steam_write(Path(str(state_file) + ".journal"), expected_state=state_file,
                                           allowed_root=library.root)
            if not recovery.ok:
                ui.notice("The interrupted Steam write was not recovered: " + recovery.message +
                          "\nThe installation is complete.", True)
            else:
                outcome = register_steam_shortcut(library, launcher, runtime, Path(runtime) / "steam-artwork",
                                                 state_file)
                ui.notice(outcome.message, not outcome.ok)
        else:
            ui.notice("Steam was left running, so WorldOverhaul was not added to its library. The installation "
                      "is complete; run setup again to retry.")
    except (OSError, SetupError) as error:
        ui.notice("The Steam shortcut was not added: " + str(error) + "\nThe installation is complete.", True)
    launch = restart_steam(library, ui)
    ui.notice(launch.message, not launch.ok or not launch.ready)
    return launch



def cleanup_steam(state_file, ui, launcher=None):
    """Remove only shortcuts this installer still positively owns.

    launcher scopes removal to one installation. Omitting it is retained only for
    legacy callers and tests that deliberately operate on a single-entry state.
    Returns True when every targeted registration is gone (or none existed) and
    False when a registration was deliberately left in place.

    An interrupted write is finished for each selected client before anything is
    removed, so a removal never overwrites the journal of an unfinished write. When
    that recovery changes the ownership record the record is re-read, and cleanup
    stops with the journal intact when recovery cannot complete.
    """
    try:
        state_file = Path(state_file)
        journal = Path(str(state_file) + ".journal")
        wanted = steam_key(launcher) if launcher else None
        complete = True
        while True:
            recorded = [entry for entry in load_steam_state(state_file)["entries"]
                        if wanted is None or entry.get("launcher") == wanted]
            restart = False
            for entry in recorded:
                library = SteamLibrary(Path(entry.get("root", "")), entry.get("account", ""))
                if not library.root.is_dir() or not library.account:
                    complete = False
                    continue
                if not ensure_steam_closed(library, ui):
                    ui.notice("Steam is running, so its WorldOverhaul shortcut was left in place. Remove it after closing Steam.")
                    complete = False
                    continue
                # Finish any interrupted write for this client before removing
                # anything: a fresh removal must never overwrite the journal that
                # still describes it. Finishing a write can add or drop ownership
                # entries, so the record is re-read before the next removal.
                recovery = recover_steam_write(journal, expected_state=state_file, allowed_root=library.root)
                if not recovery.ok:
                    ui.notice("The interrupted Steam write was not recovered: " + recovery.message +
                              "\nThe WorldOverhaul Steam shortcut was left in place.", True)
                    complete = False
                    return False
                if recovery.changed:
                    restart = True
                    break
                outcome = remove_steam_shortcut(library, state_file, launcher)
                if not outcome.ok:
                    ui.notice(outcome.message, True)
                    complete = False
            if not restart:
                return complete
    except (OSError, SetupError) as error:
        ui.notice("The Steam shortcut was left in place: " + str(error) + "\nNothing else was changed.", True)
        return False


def steam_registration_present(wrapper):
    """True when the ownership state still records a Steam shortcut for this wrapper.

    Ownership that cannot be read is treated as present: keeping the wrapper is
    safe, deleting one Steam launches is not.
    """
    try:
        state = load_steam_state(steam_state_file())
    except SetupError:
        return True
    wanted = steam_key(wrapper)
    return any(entry.get("launcher") == wanted for entry in state["entries"])


def parser():
    result = argparse.ArgumentParser(description="WorldOverhaul guided Linux setup. Normally no arguments are needed.")
    result.add_argument("--msi", help="Locate the matching MSI at another path (release checksum still applies)")
    result.add_argument("--game", help="Select SOVIET64.exe without a picker")
    modes = result.add_mutually_exclusive_group()
    modes.add_argument("--proton", action="store_true")
    modes.add_argument("--wine-prefix", help="Use this existing prefix with system Wine")
    result.add_argument("--appid", default=APP_ID)
    operations = result.add_mutually_exclusive_group()
    operations.add_argument("--uninstall", action="store_true")
    operations.add_argument("--remove-shortcuts", action="store_true")
    operations.add_argument("--cleanup-steam", action="store_true",
                            help="Retry removal of an installer-owned Steam shortcut after a previous uninstall")
    for option in ("desktop", "menu", "launch", "steam"):
        result.add_argument("--" + option, choices=("yes", "no", "ask"), default="ask")
    result.add_argument("--terminal", action="store_true", help="Use terminal prompts instead of Zenity/KDialog")
    return result


def workflow(script, args, ui, logdir):
    if not args.appid.isdecimal():
        raise SetupError("The Steam App ID must contain only decimal digits.")
    games = steam_games(args.appid)
    for game in games:
        emit("Steam game: {}\nSteam root: {}\nProton prefix: {}".format(game.game, game.root, game.prefix))
    environment = choose_environment(args, games, ui)
    runtime = environment.game.parent / "WorldOverhaul"
    operation = ("uninstall" if args.uninstall else
                 "shortcuts" if args.remove_shortcuts else
                 "cleanup" if args.cleanup_steam else "install")
    if operation == "install" and (runtime / "worldOverhaul.exe").is_file():
        emit("Existing WorldOverhaul installation found; this release will use Windows Installer's update handling.")
    if operation == "shortcuts":
        if not ui.yes("Remove only WorldOverhaul's Linux shortcuts for " + str(environment.game) + "?", False):
            raise Cancelled()
        _, wrapper, _ = shortcut_paths(environment)
        # The Steam shortcut launches this wrapper. Remove the installer-owned
        # registration first, and keep the wrapper while Steam still points at it.
        if steam_registration_present(wrapper):
            cleanup_steam(steam_state_file(), ui, wrapper)
        shortcuts(environment, {}, remove=True, keep_wrapper=steam_registration_present(wrapper))
        return
    if operation == "cleanup":
        if not ui.yes("Retry removing only WorldOverhaul's installer-owned Steam shortcut for " + str(environment.game) + "?", False):
            raise Cancelled()
        _, wrapper, _ = shortcut_paths(environment)
        cleanup_steam(steam_state_file(), ui, wrapper)
        ui.notice("WorldOverhaul Steam cleanup finished. Desktop shortcuts and user data were not changed.")
        return
    msi = select_msi(script, args.msi, ui)
    selections = {}
    steam_library = None
    if operation == "install":
        for name, label in (("desktop", "desktop"), ("menu", "application menu")):
            selected = getattr(args, name)
            selections[name] = ui.yes("Create a WorldOverhaul " + label + " shortcut?", True) if selected == "ask" else selected == "yes"
        # Steam library integration is optional and preselected. It is explained
        # here, and Steam is closed only after the files are installed.
        if args.steam != "no":
            # Stay in the client the selected game actually runs from, so a native
            # install never registers into a separate Flatpak or Snap client.
            steam_library = choose_steam_library(ui, preferred=environment.steam.root if environment.steam else None)
        selections["steam"] = steam_library is not None
    description = environment.tool.description if environment.tool else environment.wine
    summary = "{} WorldOverhaul\nMSI: {}\nGame: {}\nDestination: {}\nEnvironment: {}\nPrefix: {}".format(
        "Uninstall" if operation == "uninstall" else "Install / update", msi, environment.game, runtime, description, environment.prefix)
    if environment.steam:
        summary += "\nSteam: {}\nProton: {}".format(environment.steam.root, environment.proton_version or "the tool selected by Steam for this game")
    if environment.tool and environment.tool.flatpak:
        summary += "\nFlatpak receives access to the selected game, Steam library, prefix, MSI and setup-log folders for this invocation."
    if selections:
        summary += "\nShortcuts: " + (", ".join(name for name in ("desktop", "menu") if selections.get(name)) or "none")
    if selections.get("steam"):
        summary += ("\nSteam library: " + steam_library.label() +
                    "\nSteam is closed after the files are installed, immediately before the shortcut is written. "
                    "Forcing it closed interrupts downloads and any running Steam game.")
    if CLEAN_RELEASE and operation == "install":
        summary += ("\n\nCLEAN RELEASE: permanently deletes the entire destination folder before installing, "
                    "including settings, components, logs, cache, dumps and state. "
                    "Deleted data cannot be restored by installer rollback.")
    emit(summary)
    if not ui.yes(summary + "\n\nClose the game before continuing. Setup will stop the WorldOverhaul launcher in the selected installation before replacing files. Continue?", False):
        raise Cancelled()
    emit("Checking the selected environment before starting Windows Installerâ€¦")
    command, env = environment.command(PROBE)
    code, output = capture(command, env, timeout=60)
    emit(output)
    if code or "WORLDOVERHAUL_ENVIRONMENT_OK" not in output:
        raise SetupError("Environment preflight failed (exit {}).\n{}\nNo MSI was started.\n"
                         "Check Steam is running and logged in, the game's Proton prefix is initialized, and Protontricks is current.".format(code, output[-3000:]))
    msi_log = logdir / "install-msi.log"
    msi_log.write_bytes(b"")  # Previous success must never be mistaken for this invocation.
    command, env = environment.command(INSTALL, {"WO_MSI": str(msi), "WO_MSI_LOG": str(msi_log), "WO_OPERATION": operation})
    emit("Starting Windows Installer with the full graphical wizard. Verbose log: " + str(msi_log))
    # No timeout/kill around an MSI transaction. Cancel/rollback belong to MSI.
    with (logdir / "install-linux.log").open("a", encoding="utf-8") as output_log:
        process = subprocess.Popen(command, env=env, cwd=str(msi.parent), stdout=output_log, stderr=subprocess.STDOUT, start_new_session=True)
        while True:
            try:
                code = process.wait(timeout=30)
                break
            except subprocess.TimeoutExpired:
                emit("Windows Installer is still running. Progress/details: " + str(msi_log))
            except KeyboardInterrupt:
                emit("Setup is still running. Cancel in the Windows Installer progress window and allow rollback to finish.")
    result = msi_result(msi_log, code, logdir / "install-linux.log")
    emit("Windows Installer confirmed success ({}).".format(result))
    if operation == "uninstall":
        _, wrapper, _ = shortcut_paths(environment)
        # Remove the installer-owned Steam registration before its wrapper, and
        # keep the wrapper if that registration could not be removed.
        cleanup_steam(steam_state_file(), ui, wrapper)
        shortcuts(environment, {}, remove=True, keep_wrapper=steam_registration_present(wrapper))
        ui.notice("WorldOverhaul uninstalled. User configuration and data are preserved.")
        return
    injector = runtime / "worldOverhaul.exe"
    if not injector.is_file():
        raise SetupError("MSI finished but the launcher was not found at " + str(injector) + ". No shortcuts were created.")
    _, wrapper, _ = shortcut_paths(environment)
    # An unchecked Steam choice never removes an existing registration or the
    # wrapper it launches; --cleanup-steam is the explicit removal path.
    shortcuts(environment, selections, keep_wrapper=steam_registration_present(wrapper))
    steam_launch = None
    if selections.get("steam"):
        steam_launch = integrate_steam(steam_library, wrapper, runtime, ui, steam_state_file())
    ui.notice("WorldOverhaul installation completed.\nSetup logs: " + str(logdir) +
              ("\nMSI requested an environment restart. Launch after restarting it." if result == 3010 else ""))
    launch_allowed = result != 3010 and (steam_launch is None or steam_launch.ready)
    if result != 3010 and steam_launch is not None and not steam_launch.ready:
        for _ in range(2):
            if not ui.yes("Steam is not confirmed signed in. Retry starting Steam before launching WorldOverhaul?", True):
                break
            steam_launch = restart_steam(steam_library, ui)
            ui.notice(steam_launch.message, not steam_launch.ok or not steam_launch.ready)
            if steam_launch.ready:
                launch_allowed = True
                break
    if result != 3010 and launch_allowed and (args.launch == "yes" or (args.launch == "ask" and ui.yes("Launch WorldOverhaul now?"))):
        # Same wrapper as the shortcuts, including a visible error for runner failures.
        process = subprocess.Popen(["/bin/bash", "-c", launcher_script(environment)], cwd=str(runtime), start_new_session=True)
        emit("Launcher request started (PID {}). Steam connection and game launch are not yet confirmed.".format(process.pid))
    elif result != 3010 and not launch_allowed:
        ui.notice("WorldOverhaul was not started automatically because Steam is not confirmed running and signed in. "
                  "Start Steam, sign in, then use the WorldOverhaul shortcut; or rerun setup with --cleanup-steam or --steam ask to retry.")


def main():
    global LOG
    args = parser().parse_args(sys.argv[2:])
    ui = Dialogs(args.terminal)
    try:
        if sys.platform != "linux":
            raise SetupError("This helper runs on Linux. On Windows, open the MSI directly.")
        if os.geteuid() == 0:
            raise SetupError("Run setup as your normal desktop user, not root or sudo.")
        if platform.machine().lower() not in ("x86_64", "amd64"):
            raise SetupError("This release requires an x86-64 Linux system with Wine/Proton.")
        logdir = Path(os.environ.get("XDG_STATE_HOME", str(Path.home() / ".local/state"))) / "worldoverhaul"
        logdir.mkdir(parents=True, exist_ok=True)
        import fcntl
        with (logdir / "install-linux.lock").open("a") as lock:
            try:
                fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            except BlockingIOError:
                raise SetupError("Another WorldOverhaul Linux setup is already running.")
            # O_APPEND prevents runner output being overwritten by later Python log lines.
            (logdir / "install-linux.log").write_bytes(b"")
            (logdir / "install-msi.log").write_bytes(b"")
            with (logdir / "install-linux.log").open("a", encoding="utf-8", buffering=1) as log:
                LOG = log
                emit("WorldOverhaul Linux setup\nSystem: {}\nDesktop: {}\nPython: {}".format(
                    platform.platform(), os.environ.get("XDG_CURRENT_DESKTOP", "unknown"), platform.python_version()))
                if Path("/etc/os-release").is_file():
                    emit(Path("/etc/os-release").read_text())
                emit("Setup log: " + str(logdir / "install-linux.log"))
                try:
                    workflow(Path(sys.argv[1]).resolve(), args, ui, logdir)
                except (Cancelled, KeyboardInterrupt):
                    ui.notice("Setup canceled.")
                    return 0
                except Exception as error:
                    emit(traceback.format_exc())
                    ui.notice(str(error) + "\n\nSetup log: " + str(logdir / "install-linux.log"), True)
                    return 1
                finally:
                    LOG = None
        return 0
    except (SetupError, OSError) as error:
        ui.notice(str(error), True)
        return 1


if __name__ == "__main__":
    sys.exit(main())
