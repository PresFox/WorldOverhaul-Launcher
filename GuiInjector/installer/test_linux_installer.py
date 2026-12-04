"""Offline Linux-helper tests: fake Steam/Wine/MSI only; no installation or network.

python test_linux_installer.py [--bash /path/to/bash]
"""
import ast
import contextlib
import hashlib
import io
import json
import os
from pathlib import Path, PurePosixPath
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch, Mock

import linux_installer as setup

def _usable_bash(candidate):
    """A bash that really runs.

    Windows ships a bash.exe owned by WSL. Even with a working distribution,
    it cannot consume this Windows Python process's D:/... fixture paths.
    Require both execution and access to the same filesystem namespace.
    """
    if not candidate or not Path(candidate).is_file():
        return None
    try:
        result = subprocess.run([candidate, "-c", 'test -f "$1" && printf ok', "_", Path(__file__).resolve().as_posix()], stdout=subprocess.PIPE,
                                stderr=subprocess.DEVNULL, text=True, timeout=30)
    except (OSError, subprocess.SubprocessError):
        return None
    return candidate if result.returncode == 0 and result.stdout.strip() == "ok" else None


BASH = shutil.which("bash")
if "--bash" in sys.argv:
    index = sys.argv.index("--bash")
    BASH = sys.argv[index + 1]
    del sys.argv[index:index + 2]
BASH = _usable_bash(BASH)
SOURCE = Path(__file__).resolve().parent
ROOT = Path(os.environ.get("WO_INSTALLER_TEST_ROOT", SOURCE.parents[1] / "artifacts/Installer/linux-helper-tests"))
ROOT.mkdir(parents=True, exist_ok=True)


class Answers:
    def __init__(self, choices=(), yes=(), files=()):
        self.choices, self.answers, self.files = iter(choices), iter(yes), iter(files)
        self.questions, self.notices = [], []

    def choose(self, title, choices, default=0):
        self.questions.append((title, choices, default))
        return next(self.choices)

    def yes(self, question, default=True):
        self.questions.append((question, default))
        return next(self.answers)

    def file(self, *args, **kwargs):
        return next(self.files)

    def notice(self, text, error=False):
        self.notices.append((text, error))


class LinuxHelperTests(unittest.TestCase):
    def setUp(self):
        self.original_env = dict(os.environ)
        self.temporary = tempfile.TemporaryDirectory(prefix="fixture-", dir=ROOT)
        self.home = Path(self.temporary.name).resolve()
        self.assertEqual(os.path.commonpath([self.home, ROOT.resolve()]), str(ROOT.resolve()))
        self.addCleanup(self.temporary.cleanup)
        self.addCleanup(patch.stopall)
        patch.object(Path, "home", return_value=self.home).start()
        patch.dict(os.environ, {"XDG_DATA_HOME": str(self.home / "data"), "PATH": ""}, clear=True).start()
        patch.object(setup, "emit").start()
        self.game = self.home / "Game & tracks ' $cash `echo bad` é" / "SOVIET64.exe"
        self.game.parent.mkdir()
        self.game.write_bytes(b"fixture only")
        self.prefix = self.home / "prefix"
        self.prefix.mkdir()
        (self.prefix / "system.reg").write_text("WINE REGISTRY Version 2")
        self.environment = setup.Environment("wine", self.prefix, self.game, setup.APP_ID, wine="/usr/bin/wine", winepath="/usr/bin/winepath")

    def test_version_parsing_and_shadowed_pipx(self):
        old = self.home / "usr/bin/protontricks"
        new = self.home / ".local/bin/protontricks"
        for path in (old, new):
            path.parent.mkdir(parents=True)
            path.write_text("fixture")
            path.chmod(0o755)
        with patch.object(os, "get_exec_path", return_value=[str(old.parent)]), patch.object(os, "access", return_value=True), \
                patch.object(setup, "capture", side_effect=lambda argv: (0, "protontricks (1.14.1)" if argv[0] == str(new) else "protontricks (1.10.5)")):
            tools = setup.proton_tools()
        self.assertEqual([p.version for p in tools], [(1, 14, 1), (1, 10, 5)])
        self.assertEqual(tools[0].command, [str(new)])
        self.assertEqual(setup.version_tuple("Traceback: file 1.14.1"), ())
        self.assertEqual(setup.version_tuple("protontricks 1.15.0.dev3"), (1, 15, 0))
        self.assertEqual(setup.version_tuple("protontricks (1.14.1)"), (1, 14, 1))

    def test_flatpak_without_path_wrappers(self):
        def run(argv):
            if "info" in argv:
                return (0, "installed") if "--user" in argv else (1, "missing")
            return 0, "protontricks (1.14.1)"
        with patch.object(shutil, "which", return_value="/usr/bin/flatpak"), patch.object(setup, "capture", side_effect=run):
            found = setup.proton_tools()
        self.assertEqual(len(found), 1)
        self.assertTrue(found[0].flatpak)
        self.assertIn("--user", found[0].command)

    def test_steam_external_library_mixed_case_and_flatpak(self):
        for root in (self.home / ".local/share/Steam", self.home / ".var/app/com.valvesoftware.Steam/data/Steam"):
            (root / "SteamApps").mkdir(parents=True)
            library = self.home / "External disk é"
            apps = library / "SteamApps"
            apps.mkdir(parents=True, exist_ok=True)
            (root / "SteamApps/libraryfolders.vdf").write_text('"LibraryFolders" { "0" { "Path" "' + library.as_posix() + '" } }', encoding="utf-8")
            (apps / "appmanifest_784150.acf").write_text('"AppState" { "appid" "784150" "installdir" "Game" }')
            (apps / "common/Game").mkdir(parents=True, exist_ok=True)
            (apps / "common/Game/soviet64.EXE").write_bytes(b"game")
        games = setup.steam_games(setup.APP_ID)
        self.assertEqual(len(games), 2)
        # NTFS mounted in WSL can find this file through either casing. The
        # discovered object must be the authored mixed-case file on both kinds
        # of filesystem; its returned spelling is not the discovery contract.
        self.assertTrue(games[0].game.samefile(apps / "common/Game/soviet64.EXE"))
        self.assertTrue(games[0].prefix.parents[2].samefile(apps))
        self.assertEqual(games[0].prefix.parts[-3:], ("compatdata", "784150", "pfx"))
        self.assertNotEqual(games[0].root, games[1].root)

    def test_vdf_legacy_comments_escape_and_malformed(self):
        path = self.home / "libraries.vdf"
        path.write_text('"libraryfolders" { // comment\n"1" "a\\\\b" "label" "quote\\\"value" }')
        self.assertEqual(setup.vdf(path)["libraryfolders"], {"1": "a\\b", "label": 'quote"value'})
        path.write_text('"libraryfolders" { "1"')
        with self.assertRaises(setup.SetupError):
            setup.vdf(path)

    def test_packaged_msi_is_found_beside_script_not_cwd(self):
        msi = self.home / "WorldOverhaul-9.8.7-win-x64.msi"
        msi.write_bytes(b"package")
        with patch.object(setup, "MSI_NAME", msi.name), patch.object(setup, "MSI_SHA256", hashlib.sha256(b"package").hexdigest()):
            self.assertEqual(setup.select_msi(self.home / "install-linux.sh", None, Answers()), msi)
            renamed = self.home / 'renamed.msi'; renamed.write_bytes(b'package')
            self.assertEqual(setup.select_msi(self.home / 'install-linux.sh', str(renamed), Answers()), renamed)
            renamed.write_bytes(b'another MSI with a different cleanup policy')
            with self.assertRaisesRegex(setup.SetupError, 'checksum'):
                setup.select_msi(self.home / 'install-linux.sh', str(renamed), Answers())
            msi.write_bytes(b"corrupt")
            with self.assertRaisesRegex(setup.SetupError, "checksum"):
                setup.select_msi(self.home / "install-linux.sh", None, Answers())

    def test_missing_msi_picker_rejects_wrong_release(self):
        wrong = self.home / "WorldOverhaul-0.0.1-win-x64.msi"
        wrong.write_bytes(b"old")
        with patch.object(setup, "MSI_NAME", "WorldOverhaul-9.8.7-win-x64.msi"):
            with self.assertRaisesRegex(setup.SetupError, "belongs to"):
                setup.select_msi(self.home / "install-linux.sh", None, Answers(files=[wrong]))

    def test_old_or_unknown_protontricks_stops_before_install(self):
        args = setup.parser().parse_args(["--proton"])
        with patch.object(setup, "proton_tools", return_value=[setup.ProtonTool(["old"], (1, 10, 5), "protontricks 1.10.5")]):
            with self.assertRaisesRegex(setup.SetupError, "1.14.0"):
                setup.choose_environment(args, [], Answers())

    def test_no_arguments_offer_both_environments_and_find_proton_prefix(self):
        tool = setup.ProtonTool(["/pipx/protontricks"], (1, 14, 1), "protontricks 1.14.1")
        game = setup.SteamGame(self.home / "Steam", self.home, self.game, self.prefix)
        ui = Answers(choices=[0, 0])
        with patch.object(setup, "proton_tools", return_value=[tool]):
            environment = setup.choose_environment(setup.parser().parse_args([]), [game], ui)
        self.assertEqual(environment.prefix, self.prefix)
        self.assertIn("Plain Wine", ui.questions[0][1][1])
        self.assertEqual(environment.tool, tool)

    def test_uninitialized_proton_prefix_does_not_create_it(self):
        tool = setup.ProtonTool(["protontricks"], (1, 14, 1), "good")
        absent = self.home / "absent/pfx"
        entry = setup.SteamGame(self.home, self.home, self.game, absent)
        args = setup.parser().parse_args(["--proton", "--game", str(self.game)])
        with patch.object(setup, "proton_tools", return_value=[tool]):
            with self.assertRaisesRegex(setup.SetupError, "not initialized"):
                setup.choose_environment(args, [entry], Answers())
        self.assertFalse(absent.exists())

    def test_environment_resets_conflicting_values_and_keeps_desktop_session(self):
        with patch.dict(os.environ, {"WINEPREFIX": "/wrong", "STEAM_DIR": "/wrong", "WO_WINE": "bad", "DISPLAY": ":1", "DBUS_SESSION_BUS_ADDRESS": "bus"}):
            _, env = self.environment.command(setup.PROBE)
        self.assertEqual(env["WINEPREFIX"], str(self.prefix))
        self.assertEqual(env["WO_WINE"], "/usr/bin/wine")
        self.assertNotIn("STEAM_DIR", env)
        self.assertEqual(env["DBUS_SESSION_BUS_ADDRESS"], "bus")
        self.assertEqual(env["DISPLAY"], ":1")

    def test_flatpak_runtime_arguments_select_scope_prefix_and_narrow_access(self):
        tool = setup.ProtonTool(["/usr/bin/flatpak", "run", "--user", "--command=protontricks"], (1, 14, 1), "flatpak", True)
        entry = setup.SteamGame(PurePosixPath("/home/person/Steam"), PurePosixPath("/disk/Steam Library"), PurePosixPath("/disk/Steam Library/game/SOVIET64.exe"), PurePosixPath("/disk/Steam Library/compatdata/784150/pfx"))
        env = setup.Environment("proton", entry.prefix, entry.game, "784150", tool=tool, steam=entry, proton_version="GE-Proton")
        with patch.object(setup, "Path", PurePosixPath):
            argv, values = env.command(setup.INSTALL, {"WO_MSI": "/downloads/release.msi", "WO_MSI_LOG": "/home/person/logs/msi.log"})
        self.assertIn("--env=STEAM_COMPAT_DATA_PATH=/disk/Steam Library/compatdata/784150", argv)
        self.assertIn("--env=PROTON_VERSION=GE-Proton", argv)
        self.assertIn("--filesystem=/downloads", argv)
        self.assertNotIn("--filesystem=host", argv)
        self.assertEqual(argv[-3:], ["-c", setup.INSTALL, "784150"])
        self.assertNotIn("WINEPREFIX", values)

    def test_msi_exit_codes_and_fresh_log_required(self):
        path = self.home / "msi.log"
        with self.assertRaisesRegex(setup.SetupError, "no verbose log"):
            setup.msi_result(path, 0)
        for full, status in ((0, 0), (3010, 194)):
            path.write_text("MainEngineThread is returning " + str(full), encoding="utf-16")
            self.assertEqual(setup.msi_result(path, status), full)
        path.write_text("MainEngineThread is returning 1602")
        with self.assertRaisesRegex(setup.SetupError, "1602"):
            setup.msi_result(path, 66)
        path.write_text("MainEngineThread is returning 0")
        with self.assertRaises(setup.SetupError):
            setup.msi_result(path, 1)
        path.write_text("Wine MSI action records")
        runner = self.home / "runner.log"
        runner.write_text("WORLDOVERHAUL_MSI_EXIT=0\n")
        self.assertEqual(setup.msi_result(path, 0, runner), 0)
        runner.write_text("No msiexec reached\n")
        with self.assertRaises(setup.SetupError):
            setup.msi_result(path, 0, runner)

    def test_shortcut_update_removal_and_ownership(self):
        with patch.object(setup, "capture", return_value=(1, "")):
            setup.shortcuts(self.environment, {"desktop": True, "menu": True})
            key, wrapper, targets = setup.shortcut_paths(self.environment)
            old = hashlib.sha256((str(self.game) + "\nwine\n784150\n" + str(self.prefix) + "\n").encode()).hexdigest()[:16]
            self.assertEqual(key, old)
            self.assertIn("WINEPREFIX=", wrapper.read_text())
            self.assertIn("--", wrapper.read_text())
            setup.shortcuts(self.environment, {"desktop": False, "menu": True})
            self.assertFalse(targets["desktop"].exists())
            targets["desktop"].write_text("unrelated file")
            before = wrapper.read_bytes()
            with self.assertRaisesRegex(setup.SetupError, "unowned"):
                setup.shortcuts(self.environment, {}, remove=True)
            self.assertEqual(before, wrapper.read_bytes())
            targets["desktop"].unlink()
            setup.shortcuts(self.environment, {}, remove=True)
            self.assertFalse(wrapper.exists())
            self.assertFalse(targets["menu"].exists())

    def test_cancel_before_preflight_has_no_mutations(self):
        args = setup.parser().parse_args(["--desktop", "no", "--menu", "no", "--launch", "no"])
        with patch.object(setup, "steam_games", return_value=[]), patch.object(setup, "choose_environment", return_value=self.environment), \
                patch.object(setup, "select_msi", return_value=self.home / "release.msi"), patch.object(subprocess, "Popen") as popen:
            with self.assertRaises(setup.Cancelled):
                setup.workflow(self.home / "install-linux.sh", args, Answers(yes=[False]), self.home)
        popen.assert_not_called()
        self.assertFalse((self.game.parent / "WorldOverhaul").exists())

    def test_clean_release_warning_precedes_install_and_not_uninstall(self):
        for clean, uninstall in ((True, False), (False, False), (True, True)):
            args = setup.parser().parse_args(["--desktop", "no", "--menu", "no"] + (["--uninstall"] if uninstall else []))
            answers = Answers(yes=[False])
            with patch.object(setup, "CLEAN_RELEASE", clean), patch.object(setup, "steam_games", return_value=[]), \
                    patch.object(setup, "choose_environment", return_value=self.environment), \
                    patch.object(setup, "select_msi", return_value=self.home / "release.msi"), patch.object(subprocess, "Popen") as popen:
                with self.assertRaises(setup.Cancelled):
                    setup.workflow(self.home / "install-linux.sh", args, answers, self.home)
            self.assertEqual("CLEAN RELEASE" in answers.questions[-1][0], clean and not uninstall)
            popen.assert_not_called()

    def test_preflight_failure_starts_no_msi_or_shortcuts(self):
        args = setup.parser().parse_args(["--desktop", "yes", "--menu", "yes", "--launch", "yes"])
        with patch.object(setup, "steam_games", return_value=[]), patch.object(setup, "choose_environment", return_value=self.environment), \
                patch.object(setup, "select_msi", return_value=self.home / "release.msi"), patch.object(setup, "capture", return_value=(1, "Wrong prefix")), \
                patch.object(subprocess, "Popen") as popen, patch.object(setup, "shortcuts") as shortcuts:
            with self.assertRaisesRegex(setup.SetupError, "preflight"):
                setup.workflow(self.home / "install-linux.sh", args, Answers(yes=[True]), self.home)
        popen.assert_not_called()
        shortcuts.assert_not_called()

    def test_successful_update_and_failed_msi(self):
        runtime = self.game.parent / "WorldOverhaul"
        runtime.mkdir()
        (runtime / "worldOverhaul.exe").write_bytes(b"previous launcher")
        config = runtime / "config/launcher/settings.ini"
        config.parent.mkdir(parents=True)
        config.write_text("keep my settings")
        args = setup.parser().parse_args(["--desktop", "yes", "--menu", "yes", "--launch", "no"])
        for exitcode in (1603, 0):
            def start(*argv, **kwargs):
                self.assertTrue(kwargs["start_new_session"])
                self.assertIn("/qf", argv[0][-1])
                self.assertNotIn("/qb", argv[0][-1])
                (self.home / "install-msi.log").write_text("MainEngineThread is returning " + str(exitcode))
                return Mock(wait=Mock(return_value=exitcode & 255))
            with patch.object(setup, "steam_games", return_value=[]), patch.object(setup, "choose_environment", return_value=self.environment), \
                    patch.object(setup, "select_msi", return_value=self.home / "release.msi"), patch.object(setup, "capture", return_value=(0, "WORLDOVERHAUL_ENVIRONMENT_OK")), \
                    patch.object(subprocess, "Popen", side_effect=start), patch.object(setup, "shortcuts") as shortcuts:
                if exitcode:
                    with self.assertRaises(setup.SetupError):
                        setup.workflow(self.home / "install-linux.sh", args, Answers(yes=[True]), self.home)
                    shortcuts.assert_not_called()
                else:
                    setup.workflow(self.home / "install-linux.sh", args, Answers(yes=[True]), self.home)
                    shortcuts.assert_called_once()
            self.assertEqual(config.read_text(), "keep my settings")

    def test_terminal_uses_separate_nonseekable_streams(self):
        reader, writer = io.StringIO("\nq\n"), io.StringIO()
        with patch("builtins.open", side_effect=[reader, writer]) as opened:
            dialogs = setup.Dialogs(terminal=True)
        self.assertEqual(opened.call_args_list[0].args[1], "r")
        self.assertEqual(opened.call_args_list[1].args[1], "w")
        self.assertEqual(dialogs.choose("Pick", ["one", "two"]), 0)
        with self.assertRaises(setup.Cancelled):
            dialogs.read("Again")

    def test_embedded_python_supports_python38_syntax(self):
        ast.parse((SOURCE / "linux_installer.py").read_text(encoding="utf-8"), feature_version=(3, 8))

    @unittest.skipUnless(sys.platform == "win32", "Windows MSI helper builder required")
    def test_windows_packaging_embeds_exact_version_hash_and_standalone_program(self):
        msi = self.home / "WorldOverhaul-9.8.7-win-x64.msi"
        def make_msi(path, clean):
            import ctypes as c
            from ctypes import wintypes as w
            api = c.WinDLL('msi')
            api.MsiOpenDatabaseW.argtypes = [w.LPCWSTR, c.c_void_p, c.POINTER(w.UINT)]
            api.MsiDatabaseOpenViewW.argtypes = [w.UINT, w.LPCWSTR, c.POINTER(w.UINT)]
            db = w.UINT(); self.assertEqual(api.MsiOpenDatabaseW(str(path), 3, c.byref(db)), 0)
            try:
                for sql in ['CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` CHAR(0) LOCALIZABLE PRIMARY KEY `Property`)',
                            *( ["INSERT INTO `Property` (`Property`, `Value`) VALUES ('CLEANRELEASE', '1')"] if clean else [])]:
                    view = w.UINT(); self.assertEqual(api.MsiDatabaseOpenViewW(db, sql, c.byref(view)), 0)
                    try: self.assertEqual(api.MsiViewExecute(view, 0), 0)
                    finally: api.MsiCloseHandle(view)
                self.assertEqual(api.MsiDatabaseCommit(db), 0)
            finally: api.MsiCloseHandle(db)
        with patch.dict(os.environ, self.original_env, clear=True):
            make_msi(msi, False)
        generated = self.home / "install-linux.sh"
        system_root = next(value for key, value in self.original_env.items() if key.lower() == "systemroot")
        powershell = str(Path(system_root) / "System32/WindowsPowerShell/v1.0/powershell.exe")
        build_env = {key: value for key, value in self.original_env.items() if key.lower() != "psmodulepath"}
        result = subprocess.run([powershell, "-NoProfile", "-File", str(SOURCE / "write-linux-helper.ps1"),
                                 "-Msi", str(msi), "-Destination", str(generated)],
                                env=build_env, capture_output=True, text=True)
        self.assertEqual(result.returncode, 0, result.stderr)
        data = generated.read_bytes()
        self.assertTrue(data.startswith(b"#!/usr/bin/env bash\n"))
        self.assertNotIn(b"\r", data)
        self.assertNotIn(b"@WORLDOVERHAUL_", data)
        self.assertIn(msi.name.encode(), data)
        self.assertIn(hashlib.sha256(msi.read_bytes()).hexdigest().encode(), data)
        self.assertIn(b'CLEAN_RELEASE = "0" == "1"', data)
        clean_script = self.home / 'clean-install-linux.sh'
        clean_msi = self.home / 'WorldOverhaul-9.8.8-win-x64.msi'
        with patch.dict(os.environ, self.original_env, clear=True):
            make_msi(clean_msi, True)
        clean_result = subprocess.run([powershell, '-NoProfile', '-File', str(SOURCE / 'write-linux-helper.ps1'),
                                       '-Msi', str(clean_msi), '-Destination', str(clean_script)],
                                      env=build_env, capture_output=True, text=True)
        self.assertEqual(clean_result.returncode, 0, clean_result.stderr)
        self.assertIn(b'CLEAN_RELEASE = "1" == "1"', clean_script.read_bytes())
        if not BASH:
            # MSI generation/hash/content checks above do not need Bash. The two
            # dedicated shell tests below report their platform skip separately.
            return
        result = subprocess.run([BASH, "-n", generated.as_posix()], env=self.original_env, capture_output=True, text=True)
        self.assertEqual(result.returncode, 0, result.stderr)
        shim = self.home / "python3"
        shim.write_text('#!/bin/bash\nexec ' + setup.shlex.quote(Path(sys.executable).as_posix()) + ' "$@"\n', encoding="utf-8", newline="\n")
        shim.chmod(0o755)
        result = subprocess.run([BASH, "-c", 'PATH="$(cygpath -u "$1"):$PATH"; "$BASH" "$2" --help',
                                 "_", self.home.as_posix(), generated.as_posix()], env=self.original_env,
                                capture_output=True, text=True, encoding="utf-8", errors="replace")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("Normally no arguments are needed", result.stdout)

    @unittest.skipUnless(BASH, "Bash with access to this Python process's fixture paths required")
    def test_actual_launch_wrapper_records_failure_and_restores_selected_environment(self):
        runtime = self.game.parent / "WorldOverhaul"
        runtime.mkdir()
        wine = self.home / "fake-wine.sh"
        wine.write_text('#!/bin/bash\nprintf "fixture launch failure\\n" >&2\nprintf "%s\\n" "$PWD" "$WINEPREFIX" "$@"\nexit 7\n', encoding="utf-8", newline="\n")
        wine.chmod(0o755)
        values = {"WINEPREFIX": self.prefix.as_posix(), "WO_EXPECTED_PREFIX": self.prefix.as_posix(),
                  "WO_WINE": wine.as_posix(), "WO_GAME_EXE": self.game.as_posix(),
                  "WO_INJECTOR": (runtime / "worldOverhaul.exe").as_posix()}
        with patch.object(self.environment, "values", return_value=values):
            wrapper = setup.launcher_script(self.environment)
        env = dict(os.environ, HOME=self.home.as_posix(), XDG_STATE_HOME=(self.home / "state").as_posix(),
                   WINEPREFIX="/wrong", WO_WINE="/wrong/wine", PATH=self.original_env.get("PATH", ""), MSYS_NO_PATHCONV="1")
        result = subprocess.run([BASH, "-c", wrapper], env=env, capture_output=True, text=True, encoding="utf-8", errors="replace")
        self.assertEqual(result.returncode, 7, result.stderr)
        text = (self.home / "state/worldoverhaul/launch-linux.log").read_text(encoding="utf-8")
        self.assertIn("fixture launch failure", text)
        self.assertIn(self.prefix.as_posix(), text)
        self.assertIn((runtime / "worldOverhaul.exe").as_posix(), text)
        self.assertIn("start\n/wait\n/unix", text)
        self.assertNotIn("/wrong", text)
        self.assertIn("status 7", result.stderr)

    @unittest.skipUnless(BASH, "Bash with access to this Python process's fixture paths required")
    def test_actual_shell_preserves_paths_prefix_and_msi_arguments(self):
        wine = self.home / "fake-wine.sh"
        wine.write_text('#!/bin/bash\nprintf "%s\\n" "$@" > "$WO_RECORD"\nprintf "%s" "$WINEPREFIX" > "$WO_RECORD.prefix"\n', encoding="utf-8", newline="\n")
        wine.chmod(0o755)
        mapper = self.home / "fake-winepath.sh"
        mapper.write_text('#!/bin/bash\nprintf "%s\\n" "$2"\n', encoding="utf-8", newline="\n")
        mapper.chmod(0o755)
        msi = self.home / "release & ' $quote é.msi"
        msi.write_bytes(b"fixture")
        record = self.home / "argv.txt"
        env = dict(os.environ, PATH=self.original_env.get("PATH", ""),
                   WINEPREFIX=self.prefix.as_posix(), WO_EXPECTED_PREFIX=self.prefix.as_posix(), WO_GAME_EXE=self.game.as_posix(),
                   WO_MSI=msi.as_posix(), WO_MSI_LOG=(self.home / "msi.log").as_posix(), WO_RECORD=record.as_posix(),
                   WO_OPERATION="install", WO_WINE=wine.as_posix(), WO_WINEPATH=mapper.as_posix(), MSYS_NO_PATHCONV="1")
        result = subprocess.run([BASH, "-c", setup.INSTALL], env=env, capture_output=True, text=True, encoding="utf-8", errors="replace")
        self.assertEqual(result.returncode, 0, result.stderr)
        argv = record.read_text(encoding="utf-8").splitlines()
        self.assertEqual(argv[0:3], ["msiexec", "/i", msi.as_posix()])
        self.assertIn("GAMEEXE=" + self.game.as_posix(), argv)
        self.assertIn("HELPERGAME=" + self.game.as_posix(), argv)
        self.assertEqual(Path(str(record) + ".prefix").read_text(), self.prefix.as_posix())
        record.unlink()
        env["WO_EXPECTED_PREFIX"] = self.home.as_posix()
        result = subprocess.run([BASH, "-c", setup.INSTALL], env=env, capture_output=True, text=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertFalse(record.exists(), "Wrong prefix must stop before Wine")


class LinuxSteamTests(unittest.TestCase):
    """Isolated fixtures for the Steam library integration; never touches real Steam state."""

    def setUp(self):
        self.original_env = dict(os.environ)
        self.temporary = tempfile.TemporaryDirectory(prefix="steam-fixture-", dir=ROOT)
        self.home = Path(self.temporary.name).resolve()
        self.assertEqual(os.path.commonpath([self.home, ROOT.resolve()]), str(ROOT.resolve()))
        self.addCleanup(self.temporary.cleanup)
        self.addCleanup(patch.stopall)
        patch.object(Path, "home", return_value=self.home).start()
        patch.dict(os.environ, {"XDG_STATE_HOME": str(self.home / "state"), "XDG_DATA_HOME": str(self.home / "data")}, clear=True).start()
        patch.object(setup, "emit").start()
        # Never inspect a real client while exercising fixture transactions.
        # Tests of process discovery replace these boundaries explicitly.
        self.named_process_identity = setup._named_steam_identity
        patch.object(setup, "_named_steam_identity", return_value=None).start()
        self.state_file = self.home / "state" / "worldoverhaul" / "steam-integration.json"

    def library(self, accounts=("4242",), name="Steam library é"):
        root = self.home / name
        (root / "steamapps").mkdir(parents=True)
        for account in accounts:
            (root / "userdata" / account / "config" / "grid").mkdir(parents=True)
        return setup.SteamLibrary(root, accounts[0])

    def artwork(self, marker=b"bundled"):
        source = self.home / "steam-artwork"
        source.mkdir(exist_ok=True)
        for slot in setup.STEAM_ARTWORK:
            (source / (slot + ".png")).write_bytes(marker + slot.encode())
        return source

    def launcher(self, library, body=b"fixture launcher", name="worldOverhaul.exe"):
        runtime = library.root / "WorldOverhaul"
        (runtime / "steam-artwork").mkdir(parents=True, exist_ok=True)
        for slot in setup.STEAM_ARTWORK:
            (runtime / "steam-artwork" / (slot + ".png")).write_bytes(b"installed " + slot.encode())
        (runtime / name).write_bytes(body)
        return runtime / name

    def unrelated(self, key="0"):
        return (0x00, key.encode(), [(0x02, b"appid", 99), (0x01, b"AppName", b"User game"),
                                     (0x01, b"Exe", b"\"C:\\Other\\game.exe\""), (0x01, b"Unknown", b"keep me")])

    def handmade(self, key, launcher, name="My own launcher", identifier=777):
        """A player-made shortcut: real fields, but no installer marker."""
        return (0x00, key.encode(), [
            (0x02, b"appid", identifier),
            (0x01, b"AppName", name.encode()),
            (0x01, b"Exe", ('"' + str(launcher) + '"').encode()),
            (0x01, b"StartDir", setup.steam_start_dir(launcher.parent).encode()),
            (0x01, b"icon", b""),
            (0x01, b"LaunchOptions", b""),
        ])

    def write_catalogue(self, library, entries):
        library.catalogue().parent.mkdir(parents=True, exist_ok=True)
        library.catalogue().write_bytes(setup.serialize_shortcuts(entries))
        return library.catalogue().read_bytes()

    def appid_of(self, entry):
        return setup.vdf_int(setup.entry_fields(entry), "appid")

    def test_binary_vdf_round_trip_and_rejection(self):
        entries = [self.unrelated(), setup._steam_entry("1", Path("/games/wo/worldOverhaul.exe"), Path("/games/wo"),
                                                       "WorldOverhaul", Path("/grid/x_icon.png"), 5)]
        raw = setup.serialize_shortcuts(entries)
        parsed = setup.parse_shortcuts(raw)
        self.assertEqual(setup.serialize_shortcuts(parsed), raw, "parse/serialize must be byte identical")
        self.assertEqual(len(parsed), 2)
        self.assertEqual(setup.vdf_text(setup.entry_fields(parsed[1]), "AppName"), b"WorldOverhaul")
        self.assertEqual(self.appid_of(parsed[1]), 5)
        self.assertEqual(setup.crc32("abc"), 0x352441C2)
        self.assertEqual(setup.crc32(""), 0)
        for malformed in (b"\x00shortcuts", b"\x00shortcuts\x00\x07", setup.serialize_shortcuts([]) + b"\x00",
                          b"\x00notshortcuts\x00" + setup._serialize_object([])):
            with self.assertRaises(setup.SteamVdfError, msg=repr(malformed)):
                setup.parse_shortcuts(malformed)
        with self.assertRaises(setup.SteamVdfError):
            setup.entry_fields([(0x01, b"AppName", b"no node")])

    def test_vdf_real_shaped_fixture_round_trips_byte_for_byte(self):
        # Hand-built from an observed Valve-written shortcuts.vdf: the entry
        # carries the nonstandard "sortas" field Steam adds and the document
        # closes with an extra 0x08 after the "shortcuts" object.
        fixture = (b"\x00shortcuts\x00"
                   b"\x00" b"0" b"\x00"
                   b"\x02" b"appid" b"\x00" b"\x0a\x00\x00\x00"
                   b"\x01" b"AppName" b"\x00" b"WorldOverhaul" b"\x00"
                   b"\x01" b"Exe" b"\x00" b'"C:\\wo\\worldOverhaul.exe"' b"\x00"
                   b"\x01" b"sortas" b"\x00" b"WorldOverhaul" b"\x00"
                   b"\x00" b"tags" b"\x00"
                   b"\x08\x08\x08\x08")
        parsed = setup.parse_shortcuts(fixture)
        self.assertEqual(len(parsed), 1)
        self.assertEqual(self.appid_of(parsed[0]), 10)
        self.assertEqual(setup.vdf_text(setup.entry_fields(parsed[0]), "Exe"), b'"C:\\wo\\worldOverhaul.exe"')
        self.assertEqual(setup.vdf_text(setup.entry_fields(parsed[0]), "sortas"), b"WorldOverhaul")
        self.assertEqual(setup.serialize_shortcuts(parsed), fixture, "a real-shaped catalogue round trips unchanged")

    def test_vdf_writes_the_canonical_terminator_and_rejects_other_trailing_bytes(self):
        entries = [self.unrelated(), setup._steam_entry("1", Path("/games/wo/worldOverhaul.exe"),
                                                       Path("/games/wo"), "WorldOverhaul",
                                                       Path("/grid/x_icon.png"), 5)]
        raw = setup.serialize_shortcuts(entries)
        self.assertTrue(raw.endswith(b"\x08\x08"), "the document carries the extra end marker")
        self.assertEqual(setup.serialize_shortcuts(setup.parse_shortcuts(raw)), raw)
        # Redundant end markers from other shortcut managers still load.
        self.assertEqual(setup.parse_shortcuts(raw + b"\x08\x08"), setup.parse_shortcuts(raw))
        for foreign in (raw + b"\x00", raw + b"\x07", raw + b"x", b"", b"\x00shortcuts"):
            with self.assertRaises(setup.SteamVdfError, msg=repr(foreign[-4:])):
                setup.parse_shortcuts(foreign)

    def test_vdf_rejects_oversized_and_deeply_nested_input(self):
        oversized = b"\x00shortcuts\x00" + b"\x00" * (setup.STEAM_MAX_CATALOGUE_BYTES + 1)
        with self.assertRaises(setup.SteamVdfError):
            setup.parse_shortcuts(oversized)
        depth = setup.STEAM_MAX_VDF_DEPTH + 4
        deep = b"\x00shortcuts\x00" + b"".join(b"\x00" + str(index).encode() + b"\x00" for index in range(depth))
        deep += b"\x08" * depth + b"\x08"
        with self.assertRaises(setup.SteamVdfError):
            setup.parse_shortcuts(deep)

    def test_reused_id_is_refused_and_renamed_entry_is_not_adopted(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        journal = Path(str(self.state_file) + ".journal")
        # The state still claims this id, but the catalogue entry now belongs to
        # somebody else's program. Retargeting it would hijack that shortcut.
        setup.save_steam_state(self.state_file, {"schemaVersion": 1, "entries": [
            {"root": setup.steam_key(library.root), "account": library.account, "launcher": setup.steam_key(launcher),
             "name": "WorldOverhaul", "id": 4321, "catalogue": "", "artwork": {}}]})
        foreign = setup._steam_entry("0", Path("/other/other.exe"), Path("/other"), "Somebody else",
                                     Path("/other/icon.png"), 4321)
        before = self.write_catalogue(library, [foreign])
        refused = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file)
        self.assertFalse(refused.ok, "a reused id is never retargeted")
        self.assertEqual(library.catalogue().read_bytes(), before, "the unrelated shortcut is untouched")
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"][0]["id"], 4321)
        self.assertFalse(journal.exists(), "a refused write leaves no journal")

        # A shortcut the player built by hand from our launcher - with no
        # installer marker - keeps its own identity and is never adopted.
        setup.save_steam_state(self.state_file, {"schemaVersion": 1, "entries": []})
        self.write_catalogue(library, [self.handmade("0", launcher, "My own launcher", 777)])
        added = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file)
        self.assertTrue(added.ok, added.message)
        catalogue = setup.parse_shortcuts(library.catalogue().read_bytes())
        self.assertEqual(len(catalogue), 2, "the player's shortcut is kept and a fresh entry is added")
        kept = next(item for item in catalogue if self.appid_of(item) == 777)
        self.assertEqual(setup.vdf_text(setup.entry_fields(kept), "AppName"), b"My own launcher")
        self.assertNotEqual(setup.load_steam_state(self.state_file)["entries"][0]["id"], 777)
        self.assertFalse(journal.exists(), "a completed write leaves no journal")

        # An entry that carries our marker and starts our exact wrapper is
        # positively owned and updated in place instead of duplicated.
        setup.save_steam_state(self.state_file, {"schemaVersion": 1, "entries": []})
        marked = setup._steam_entry("0", launcher, launcher.parent, "WorldOverhaul",
                                    Path("/grid/old_icon.png"), 4242)
        self.write_catalogue(library, [marked])
        adopted = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file)
        self.assertTrue(adopted.ok, adopted.message)
        adopted_catalogue = setup.parse_shortcuts(library.catalogue().read_bytes())
        self.assertEqual(len(adopted_catalogue), 1, "the marked entry is adopted, not duplicated")
        self.assertEqual(self.appid_of(adopted_catalogue[0]), 4242)
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"][0]["id"], 4242)

    def test_user_icon_and_launch_options_survive_an_update(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        first = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file,
                                             launch_options="-owned")
        self.assertTrue(first.ok, first.message)
        identifier = setup.load_steam_state(self.state_file)["entries"][0]["id"]

        def fields():
            entries = setup.parse_shortcuts(library.catalogue().read_bytes())
            return setup.entry_fields(next(item for item in entries if self.appid_of(item) == identifier))

        self.assertEqual(setup.vdf_text(fields(), "LaunchOptions"), b"-owned")
        # A value this installer wrote itself is still ours to replace.
        second = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file,
                                              launch_options="-replaced")
        self.assertTrue(second.ok, second.message)
        self.assertEqual(setup.vdf_text(fields(), "LaunchOptions"), b"-replaced")
        # The player's own edits are not.
        catalogue = setup.parse_shortcuts(library.catalogue().read_bytes())
        owned = setup.entry_fields(next(item for item in catalogue if self.appid_of(item) == identifier))
        setup.vdf_put(owned, "icon", 0x01, b"C:\\My Icons\\custom.png")
        setup.vdf_put(owned, "LaunchOptions", 0x01, b"-windowed")
        self.write_catalogue(library, catalogue)
        third = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file,
                                             launch_options="-force-d3d11")
        self.assertTrue(third.ok, third.message)
        self.assertEqual(setup.vdf_text(fields(), "icon"), b"C:\\My Icons\\custom.png")
        self.assertEqual(setup.vdf_text(fields(), "LaunchOptions"), b"-windowed")
        fourth = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file,
                                              launch_options="-force-d3d11")
        self.assertTrue(fourth.ok, fourth.message)
        self.assertEqual(setup.vdf_text(fields(), "icon"), b"C:\\My Icons\\custom.png")
        self.assertEqual(setup.vdf_text(fields(), "LaunchOptions"), b"-windowed")

    def test_artwork_grid_names_and_collision_safe_ids(self):
        self.assertEqual(setup.steam_artwork_name("cover", 5), "5p.png")
        self.assertEqual(setup.steam_artwork_name("landscape", 5), "5.png")
        self.assertEqual(setup.steam_artwork_name("hero", 5), "5_hero.png")
        self.assertEqual(setup.steam_artwork_name("logo", 5), "5_logo.png")
        self.assertEqual(setup.steam_artwork_name("icon", 5), "5_icon.png")
        self.assertEqual(setup.steam_artwork_name("cover", 2147527629), "2147527629p.png")
        self.assertEqual(setup.STEAM_ARTWORK, ("cover", "landscape", "hero", "logo", "icon"))
        taken = setup.unsigned_id(setup.crc32("x") | 0x80000000)
        existing = [(0x00, b"7", [(0x02, b"appid", taken)]), self.unrelated("8")]
        first = setup.allocate_steam_id(existing, "/seed")
        second = setup.allocate_steam_id(existing, "/seed")
        self.assertEqual(first, second, "allocation must be stable for one installation")
        self.assertEqual(setup.unsigned_id(first) & 0x80000000, 0x80000000, "shortcut ids use the unsigned range")
        self.assertNotEqual(setup.unsigned_id(first), setup.BASE_GAME_ID)
        self.assertNotEqual(setup.unsigned_id(first), taken, "an allocated id must avoid existing entries")
        self.assertEqual(setup.unsigned_id(setup.unsigned_id(first)), setup.unsigned_id(first))

    def test_register_is_idempotent_and_preserves_user_edits(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        original = self.write_catalogue(library, [self.unrelated()])
        first = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file)
        self.assertTrue(first.ok, first.message)
        self.assertTrue(first.changed)
        catalogue = setup.parse_shortcuts(library.catalogue().read_bytes())
        self.assertEqual(len(catalogue), 2)
        self.assertEqual(setup.serialize_shortcuts([catalogue[0]]), original, "the unrelated entry is preserved in place")
        state = setup.load_steam_state(self.state_file)
        self.assertEqual(len(state["entries"]), 1)
        identifier = state["entries"][0]["id"]
        entry = next(item for item in catalogue if self.appid_of(item) == identifier)
        self.assertIn("worldOverhaul.exe", setup.vdf_text(setup.entry_fields(entry), "Exe").decode())
        self.assertEqual(hashlib.sha256(library.catalogue().read_bytes()).hexdigest(), state["entries"][0]["catalogue"])
        for slot in setup.STEAM_ARTWORK:
            self.assertTrue((library.grid() / setup.steam_artwork_name(slot, identifier)).is_file(), slot)
        second = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file)
        self.assertTrue(second.ok and not second.changed, "re-registering an unchanged installation is a no-op")
        self.assertEqual(library.catalogue().read_bytes(), setup.serialize_shortcuts(catalogue))
        setup.vdf_put(setup.entry_fields(catalogue[1]), "AppName", 0x01, b"My WorldOverhaul")
        self.write_catalogue(library, catalogue)
        third = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file)
        self.assertTrue(third.ok, third.message)
        updated = setup.parse_shortcuts(library.catalogue().read_bytes())
        self.assertEqual(len(updated), 2, "no duplicate entry is created")
        renamed = next(item for item in updated if self.appid_of(item) == identifier)
        self.assertEqual(setup.vdf_text(setup.entry_fields(renamed), "AppName"), b"My WorldOverhaul")
        icon = library.grid() / setup.steam_artwork_name("icon", identifier)
        icon.write_bytes(b"user artwork")
        fourth = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file)
        self.assertTrue(fourth.ok, fourth.message)
        self.assertEqual(icon.read_bytes(), b"user artwork", "user artwork survives an update")
        restored = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file, restore_artwork=True)
        self.assertTrue(restored.ok, restored.message)
        self.assertNotEqual(icon.read_bytes(), b"user artwork", "an explicit restore replaces the artwork")

    def test_remove_only_owned_entry_and_protects_repointed(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        self.write_catalogue(library, [self.unrelated()])
        self.assertTrue(setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file).ok)
        identifier = setup.load_steam_state(self.state_file)["entries"][0]["id"]
        icon = library.grid() / setup.steam_artwork_name("icon", identifier)
        self.assertTrue(icon.is_file())
        removed = setup.remove_steam_shortcut(library, self.state_file)
        self.assertTrue(removed.ok and removed.changed, removed.message)
        leftovers = setup.parse_shortcuts(library.catalogue().read_bytes())
        self.assertEqual(len(leftovers), 1)
        self.assertEqual(setup.serialize_shortcuts(leftovers), setup.serialize_shortcuts([self.unrelated()]))
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"], [])
        self.assertFalse(icon.exists(), "owned artwork is removed with the shortcut")
        again = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file)
        self.assertTrue(again.ok, again.message)
        entries = setup.parse_shortcuts(library.catalogue().read_bytes())
        repointed = next(item for item in entries if self.appid_of(item) == identifier)
        setup.vdf_put(setup.entry_fields(repointed), "Exe", 0x01, b"\"C:\\SomewhereElse\\other.exe\"")
        self.write_catalogue(library, entries)
        protected = setup.remove_steam_shortcut(library, self.state_file)
        self.assertTrue(protected.ok and not protected.changed, "a repointed entry is not removed")
        self.assertTrue(any(self.appid_of(item) == identifier for item in setup.parse_shortcuts(library.catalogue().read_bytes())))

    def test_recovery_finalizes_and_leaves_mismatch_for_review(self):
        self.assertTrue(setup.recover_steam_write(self.home / "state" / "absent.journal").ok)
        library = self.library()
        launcher = self.launcher(library)
        identifier = 555
        before = self.write_catalogue(library, [self.unrelated()])
        entry = setup._steam_entry_state(setup.steam_key(library.root), library.account, setup.steam_key(launcher),
                                         "WorldOverhaul", identifier, "unused")
        target = setup.serialize_shortcuts([self.unrelated(), setup._steam_entry(
            "1", launcher, launcher.parent, "WorldOverhaul", Path("icon"), identifier)])
        entry["catalogue"] = hashlib.sha256(target).hexdigest()
        backup = setup._backup(setup.steam_backup_dir(self.state_file), library.catalogue().name, before)
        state_record = {"previous": None, "backup": None,
                        "document": {"schemaVersion": 1, "entries": [entry]}}
        files = [{"path": str(library.catalogue()), "previous": hashlib.sha256(before).hexdigest(),
                  "target": hashlib.sha256(target).hexdigest(), "backup": str(backup)}]
        journal = Path(str(self.state_file) + ".journal")
        journal.parent.mkdir(parents=True, exist_ok=True)
        # Every recorded Steam file already holds this transaction's target, so the
        # interrupted registration is finished - its state participant included.
        library.catalogue().write_bytes(target)
        journal.write_text(json.dumps({"schema": 2, "operation": "register", "state": str(self.state_file),
                                       "entry": entry, "stateRecord": state_record, "files": files}),
                           encoding="utf-8")
        finished = setup.recover_steam_write(journal)
        self.assertTrue(finished.ok and finished.changed, finished.message)
        self.assertEqual([item["id"] for item in setup.load_steam_state(self.state_file)["entries"]], [identifier])
        self.assertFalse(journal.exists())
        # A catalogue that holds neither the recorded previous nor the recorded
        # target is somebody else's: it is left for review, never overwritten.
        journal.write_text(json.dumps({"schema": 2, "operation": "register", "state": str(self.state_file),
                                       "entry": entry, "stateRecord": state_record,
                                       "files": [{"path": str(library.catalogue()), "previous": "0" * 64,
                                                  "target": "1" * 64, "backup": str(backup)}]}),
                           encoding="utf-8")
        review = setup.recover_steam_write(journal)
        self.assertFalse(review.ok, review.message)
        self.assertEqual(library.catalogue().read_bytes(), target, "the foreign catalogue is untouched")
        self.assertTrue(journal.exists(), "an unexpected catalogue change must be left for review")

    def test_recovery_refuses_a_journal_without_an_ownership_state_snapshot(self):
        library = self.library()
        launcher = self.launcher(library)
        identifier = 555
        written = self.write_catalogue(library, [setup._steam_entry(
            "0", launcher, launcher.parent, "WorldOverhaul", "", identifier)])
        entry = setup._steam_entry_state(setup.steam_key(library.root), library.account, setup.steam_key(launcher),
                                         "WorldOverhaul", identifier, hashlib.sha256(written).hexdigest())
        journal = Path(str(self.state_file) + ".journal")
        journal.parent.mkdir(parents=True, exist_ok=True)
        # The older journal form only recorded the catalogue and no pre-write
        # ownership state, so merging its entry could overwrite whatever the state
        # file holds now. It is refused instead of mutated.
        journal.write_text(json.dumps({"state": str(self.state_file), "catalogue": str(library.catalogue()),
                                       "previous": "", "target": entry["catalogue"], "entry": entry}),
                           encoding="utf-8")
        refused = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertFalse(refused.ok, refused.message)
        self.assertIn("snapshot", refused.message)
        self.assertIn("review", refused.message)
        self.assertEqual(library.catalogue().read_bytes(), written, "a legacy journal writes nothing at all")
        self.assertFalse(self.state_file.exists(), "no ownership record is invented for it")
        self.assertTrue(journal.exists(), "the unsafe journal is kept for review")

    def test_recovery_refuses_a_named_client_without_executable_access(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        self.write_catalogue(library, [self.unrelated()])
        journal = self.interrupted_registration(library, launcher, artwork,
                                                lambda path: path == self.state_file)
        catalogue = library.catalogue().read_bytes()
        grid = {path.name: path.read_bytes() for path in library.grid().iterdir()}
        # Discovery now uses the live process name/UID/start time, without exe
        # access. Such a named client remains in the pid list and blocks writes.
        listing = setup.SteamProcesses([2])
        with patch.object(setup, "steam_processes", return_value=listing):
            left = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertFalse(left.ok, left.message)
        self.assertIn("could not be inspected, so the interrupted", left.message)
        self.assertEqual(library.catalogue().read_bytes(), catalogue, "an unreadable client means zero writes")
        self.assertEqual({path.name: path.read_bytes() for path in library.grid().iterdir()}, grid)
        self.assertFalse(self.state_file.exists(), "no ownership record is finished")
        self.assertTrue(journal.exists(), "the journal is kept for review")
        # The same check runs again immediately before the first write, so a
        # client that only becomes uninspectable after the first gate still
        # writes nothing at all.
        calls = []

        def processes(root):
            calls.append(root)
            return setup.SteamProcesses() if len(calls) == 1 else listing

        with patch.object(setup, "steam_processes", side_effect=processes):
            late = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertFalse(late.ok, late.message)
        self.assertIn("was being recovered", late.message)
        self.assertEqual(library.catalogue().read_bytes(), catalogue)
        self.assertEqual({path.name: path.read_bytes() for path in library.grid().iterdir()}, grid)
        self.assertFalse(self.state_file.exists())
        self.assertTrue(journal.exists())

    def test_recovery_never_lets_a_registration_delete_a_file(self):
        library = self.library()
        launcher = self.launcher(library)
        raw = self.write_catalogue(library, [self.unrelated()])
        entry = setup._steam_entry_state(setup.steam_key(library.root), library.account, setup.steam_key(launcher),
                                         "WorldOverhaul", 4242, "unused")
        backup = setup._backup(setup.steam_backup_dir(self.state_file), library.catalogue().name, raw)
        state_record = {"previous": None, "backup": None,
                        "document": {"schemaVersion": 1, "entries": [entry]}}
        record = {"path": str(library.catalogue()), "previous": hashlib.sha256(raw).hexdigest(),
                  "target": None, "backup": str(backup)}
        journal = Path(str(self.state_file) + ".journal")
        journal.parent.mkdir(parents=True, exist_ok=True)
        # A file with no target is meant to end up absent. A registration can
        # never say that, and a removal may only say it about artwork.
        for operation in ("register", None, "remove"):
            document = {"schema": 2, "state": str(self.state_file), "entry": entry,
                        "stateRecord": state_record, "files": [record]}
            if operation is not None:
                document["operation"] = operation
            journal.write_text(json.dumps(document), encoding="utf-8")
            refused = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
            self.assertFalse(refused.ok, refused.message)
            self.assertIn("no target", refused.message)
            self.assertEqual(library.catalogue().read_bytes(), raw, "no journal may delete the user's catalogue")
            self.assertTrue(journal.exists())

    def test_choose_steam_library_single_multiple_none(self):
        self.assertIsNone(setup.choose_steam_library(Answers(), roots=[self.home / "absent"]))
        single_root = self.home / "one"
        (single_root / "userdata" / "111").mkdir(parents=True)
        single = setup.choose_steam_library(Answers(), roots=[single_root])
        self.assertEqual((single.root, single.account), (single_root, "111"))
        multi_root = self.home / "two"
        for account in ("111", "222"):
            (multi_root / "userdata" / account).mkdir(parents=True)
        answers = Answers(choices=[1])
        chosen = setup.choose_steam_library(answers, roots=[multi_root])
        self.assertEqual(chosen.account, "222")
        self.assertEqual(len(answers.questions), 1)
        self.assertIn("Steam user 222", answers.questions[0][1][1])
        signed_out = self.home / "signed-out"
        (signed_out / "steamapps").mkdir(parents=True)
        notice = Answers()
        self.assertIsNone(setup.choose_steam_library(notice, roots=[signed_out]))
        self.assertEqual(len(notice.notices), 1, "a detected but signed-out client must be explained")

    def test_steam_processes_uses_live_client_identity_across_installations(self):
        # The current shutdown policy sees this user's live Steam front ends
        # across client roots. Arbitrary /proc entries do not become clients.
        with patch.object(setup.sys, "platform", "linux"), \
             patch.object(setup.os, "getuid", create=True, return_value=1000), \
             patch.object(setup.os, "listdir", return_value=["1", "2", "self"]), \
             patch.object(setup, "_named_steam_identity", side_effect=lambda pid: (1000, 55) if pid == 2 else None):
            self.assertEqual(setup.steam_processes(self.home / "another-client-root"), [2])

    def test_shortcuts_keep_wrapper_for_steam_only(self):
        environment = setup.Environment("wine", self.home / "prefix", self.home / "Game" / "SOVIET64.exe", setup.APP_ID,
                                        wine="/usr/bin/wine", winepath="/usr/bin/winepath")
        environment.prefix.mkdir(parents=True)
        environment.game.parent.mkdir(parents=True)
        environment.game.write_bytes(b"fixture")
        with patch.object(setup, "capture", return_value=(1, "")):
            setup.shortcuts(environment, {"desktop": False, "menu": False, "steam": True})
            key, wrapper, targets = setup.shortcut_paths(environment)
            self.assertTrue(wrapper.is_file(), "a Steam-only selection keeps the launch wrapper")
            self.assertFalse(targets["desktop"].exists())
            self.assertFalse(targets["menu"].exists())
            setup.shortcuts(environment, {})
            self.assertFalse(wrapper.exists(), "a deselected install removes the wrapper")
            setup.shortcuts(environment, {"steam": True})
            self.assertTrue(wrapper.is_file())
            setup.shortcuts(environment, {}, remove=True, keep_wrapper=True)
            self.assertTrue(wrapper.is_file(), "removal keeps the wrapper while Steam still launches it")
            setup.shortcuts(environment, {}, remove=True, keep_wrapper=False)
            self.assertFalse(wrapper.exists(), "removal with no registration drops the wrapper")

    def test_integrate_and_cleanup_are_never_fatal(self):
        library = self.library()
        artwork = self.artwork()
        missing = library.root / "WorldOverhaul" / "worldOverhaul.exe"
        notice = Answers()
        with patch.object(setup, "steam_processes", return_value=[]), \
             patch.object(setup, "restart_steam", return_value=setup.SteamLaunchOutcome(False, False, "Steam unavailable.")):
            setup.integrate_steam(library, missing, missing.parent, notice, self.state_file)
        self.assertTrue(notice.notices, "an unavailable launcher is reported, not raised")
        self.assertTrue(notice.notices[-1][1], "the unavailable launcher notice is an error")
        launcher = self.launcher(library)
        success = Answers()
        with patch.object(setup, "steam_processes", return_value=[]), \
             patch.object(setup, "restart_steam", return_value=setup.SteamLaunchOutcome(True, True, "Steam restarted.")):
            setup.integrate_steam(library, launcher, launcher.parent, success, self.state_file)
        self.assertTrue(success.notices, success.notices)
        self.assertFalse(success.notices[-1][1], success.notices)
        self.assertEqual(len(setup.load_steam_state(self.state_file)["entries"]), 1)
        identifier = setup.load_steam_state(self.state_file)["entries"][0]["id"]
        icon = library.grid() / setup.steam_artwork_name("icon", identifier)
        self.assertTrue(icon.is_file())
        cleanup = Answers()
        with patch.object(setup, "steam_processes", return_value=[]):
            setup.cleanup_steam(self.state_file, cleanup)
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"], [])
        self.assertEqual([notice for notice in cleanup.notices if notice[1]], [], "a clean removal has no error notice")
        self.assertFalse(icon.exists(), "cleanup removes the owned artwork")
        self.assertEqual(artwork.is_dir(), True)

    def test_steam_state_and_backup_locations(self):
        self.assertEqual(setup.steam_state_file(), self.state_file)
        self.assertEqual(setup.steam_backup_dir(self.state_file), self.state_file.parent / "steam-backups")
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"], [], "a missing state file reads as empty")
        setup.save_steam_state(self.state_file, {"schemaVersion": 1, "entries": [{"root": "r"}]})
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"], [{"root": "r"}])
        self.state_file.write_text("not json", encoding="utf-8")
        with self.assertRaisesRegex(setup.SetupError, "not valid JSON"):
            setup.load_steam_state(self.state_file)
        self.state_file.write_text("[1, 2]", encoding="utf-8")
        with self.assertRaisesRegex(setup.SetupError, "unexpected shape"):
            setup.load_steam_state(self.state_file)
        self.state_file.write_text(json.dumps({"entries": "not a list"}), encoding="utf-8")
        with self.assertRaisesRegex(setup.SetupError, "unexpected shape"):
            setup.load_steam_state(self.state_file)
        self.state_file.unlink()
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"], [],
                         "only an absent state file reads as empty")
        # A state file that exists but cannot be read must never look absent:
        # treating it as empty would drop the ownership records of every install.
        with patch.object(Path, "read_text", side_effect=PermissionError("denied")):
            with self.assertRaisesRegex(setup.SetupError, "could not read"):
                setup.load_steam_state(self.state_file)

    def test_steam_launch_route_and_readiness(self):
        native = self.home / "native-steam"
        (native / "userdata" / "4242" / "config").mkdir(parents=True)
        (native / "steam.sh").write_text("#!/bin/sh\n", encoding="utf-8")
        self.assertEqual(setup.steam_launch_command(native), [str(native / "steam.sh")])
        flatpak = self.home / ".var" / "app" / "com.valvesoftware.Steam" / "data" / "Steam"
        (flatpak / "userdata" / "4242" / "config").mkdir(parents=True)
        with patch.object(setup.shutil, "which", side_effect=lambda name: "/usr/bin/" + name if name == "flatpak" else None):
            self.assertEqual(setup.steam_launch_command(flatpak), ["flatpak", "run", "com.valvesoftware.Steam"])
        library = setup.SteamLibrary(native, "4242")
        launched = []
        class Process:
            pid = 321
        def popen(command, **kwargs):
            launched.append((command, kwargs))
            return Process()
        with patch.object(setup.subprocess, "Popen", side_effect=popen), \
             patch.object(setup, "steam_ready", side_effect=[False, True]), \
             patch.object(setup.time, "sleep", return_value=None):
            outcome = setup.restart_steam(library, Answers(yes=[True]), timeout=2, interval=0)
        self.assertTrue(outcome.ready, outcome.message)
        self.assertEqual(launched[0][0], [str(native / "steam.sh")])
        self.assertTrue(launched[0][1].get("start_new_session"))
        # A running process is not proof of a signed-in session, so declining the
        # readiness prompt still allows the install but never claims readiness.
        with patch.object(setup, "steam_ready", return_value=True):
            declined = setup.restart_steam(library, Answers(yes=[False]))
        self.assertTrue(declined.ok)
        self.assertFalse(declined.ready, "running Steam is not confirmation of sign-in")
        self.assertIn("sign in", declined.message.lower())
        # The selected client's own graceful shutdown route is preferred.
        self.assertEqual(setup.steam_shutdown_command(native), [str(native / "steam.sh"), "-shutdown"])
        # A client that never appears is reported instead of assumed ready.
        with patch.object(setup, "steam_ready", return_value=False), \
             patch.object(setup.subprocess, "Popen", side_effect=popen), \
             patch.object(setup.time, "sleep", return_value=None):
            timed_out = setup.restart_steam(library, Answers(), timeout=0, interval=0)
        self.assertFalse(timed_out.ok)
        self.assertFalse(timed_out.ready)

    def test_close_outcome_remembers_installer_closed_steam(self):
        library = self.library()
        with patch.object(setup, "steam_processes", return_value=[7]), \
             patch.object(setup, "request_steam_shutdown") as shutdown, \
             patch.object(setup, "_wait_steam_gone", return_value=True), \
             patch.object(setup, "_signal_process") as signal_process:
            outcome = setup.ensure_steam_closed(library, Answers())
        self.assertTrue(outcome.closed)
        self.assertTrue(outcome.closed_by_installer)
        shutdown.assert_called_once_with(library.root)
        signal_process.assert_not_called()

    def test_cleanup_filters_to_the_requested_launcher(self):
        library = self.library()
        first_runtime = library.root / "First"
        second_runtime = library.root / "Second"
        first_runtime.mkdir()
        second_runtime.mkdir()
        first = first_runtime / "worldOverhaul.exe"
        second = second_runtime / "worldOverhaul.exe"
        first.write_bytes(b"first")
        second.write_bytes(b"second")
        artwork = self.artwork()
        first_outcome = setup.register_steam_shortcut(library, first, first.parent, artwork, self.state_file)
        second_outcome = setup.register_steam_shortcut(library, second, second.parent, artwork, self.state_file)
        self.assertTrue(first_outcome.ok, first_outcome.message)
        self.assertTrue(second_outcome.ok, second_outcome.message)
        cleanup = Answers()
        with patch.object(setup, "ensure_steam_closed", return_value=setup.SteamCloseOutcome(True, False, False)):
            setup.cleanup_steam(self.state_file, cleanup, launcher=first)
        recorded = setup.load_steam_state(self.state_file)["entries"]
        self.assertEqual([entry["launcher"] for entry in recorded], [setup.steam_key(second)])
        catalogue = setup.parse_shortcuts(library.catalogue().read_bytes())
        self.assertEqual(len(catalogue), 1)
        self.assertEqual(setup.vdf_text(setup.entry_fields(catalogue[0]), "Exe").decode(), '"' + str(second) + '"')

    def test_parser_exposes_steam_option(self):
        self.assertEqual(setup.parser().parse_args([]).steam, "ask")
        self.assertEqual(setup.parser().parse_args(["--steam", "no"]).steam, "no")
        self.assertEqual(setup.parser().parse_args(["--steam", "yes"]).steam, "yes")


    def test_steam_key_case_handling_follows_the_platform(self):
        # POSIX shortcut identity is exact; Windows keeps its folded path rules.
        # The helper must not hard-code either one.
        with patch.object(setup.os.path, "normcase", side_effect=lambda value: value):
            self.assertNotEqual(setup.steam_key("/Games/WO/worldOverhaul.exe"),
                                setup.steam_key("/games/wo/worldOverhaul.exe"),
                                "case-different launchers are different shortcuts on POSIX")
        folded = setup.steam_key("/Games/WO/worldOverhaul.exe") == setup.steam_key("/games/wo/worldOverhaul.exe")
        self.assertEqual(folded, os.name == "nt")

    def test_entry_paths_are_quoted_and_a_custom_start_dir_survives(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        start = launcher.parent
        self.assertTrue(setup.register_steam_shortcut(
            library, launcher, start, artwork, self.state_file).ok)
        identifier = setup.load_steam_state(self.state_file)["entries"][0]["id"]

        def fields():
            entries = setup.parse_shortcuts(library.catalogue().read_bytes())
            return setup.entry_fields(next(item for item in entries if self.appid_of(item) == identifier))

        self.assertEqual(setup.vdf_text(fields(), "Exe"), ('"' + str(launcher) + '"').encode())
        self.assertEqual(setup.vdf_text(fields(), "StartDir"), setup.steam_start_dir(start).encode())
        self.assertTrue(setup.vdf_text(fields(), "StartDir").endswith(b'/"'),
                        "Steam stores a quoted working directory with a trailing separator")
        entries = setup.parse_shortcuts(library.catalogue().read_bytes())
        owned = setup.entry_fields(next(item for item in entries if self.appid_of(item) == identifier))
        setup.vdf_put(owned, "StartDir", 0x01, b'"D:\\elsewhere\\"')
        self.write_catalogue(library, entries)
        again = setup.register_steam_shortcut(library, launcher, start, artwork, self.state_file)
        self.assertTrue(again.ok, again.message)
        self.assertEqual(setup.vdf_text(fields(), "StartDir"), b'"D:\\elsewhere\\"',
                         "a working directory the player changed is not reset")

    def test_missing_artwork_is_a_reported_failure_without_writes(self):
        library = self.library()
        launcher = self.launcher(library)
        partial = self.home / "steam-artwork-partial"
        partial.mkdir()
        for slot in ("cover", "landscape", "hero", "logo"):
            (partial / (slot + ".png")).write_bytes(b"bundled " + slot.encode())
        before = self.write_catalogue(library, [self.unrelated()])
        outcome = setup.register_steam_shortcut(library, launcher, launcher.parent, partial, self.state_file)
        self.assertFalse(outcome.ok)
        self.assertIn("artwork is incomplete", outcome.message)
        self.assertIn("icon", outcome.message)
        self.assertEqual(library.catalogue().read_bytes(), before, "the catalogue is untouched")
        self.assertFalse(setup.load_steam_state(self.state_file)["entries"], "no ownership is recorded")
        self.assertFalse(Path(str(self.state_file) + ".journal").exists())
        self.assertEqual(list(library.grid().iterdir()), [], "no artwork is written")

    def test_jpg_artwork_alternatives_install_and_are_removed(self):
        library = self.library()
        launcher = self.launcher(library)
        alternate = self.home / "steam-artwork-jpg"
        alternate.mkdir()
        for slot in setup.STEAM_ARTWORK:
            (alternate / (slot + ".jpg")).write_bytes(b"jpeg " + slot.encode())
        # A PNG for the same slot, when present, wins over the JPEG alternative.
        (alternate / "hero.png").write_bytes(b"png hero")
        first = setup.register_steam_shortcut(library, launcher, launcher.parent, alternate, self.state_file)
        self.assertTrue(first.ok, first.message)
        identifier = setup.load_steam_state(self.state_file)["entries"][0]["id"]
        installed = {path.name for path in library.grid().iterdir()}
        self.assertEqual(installed, {
            setup.steam_artwork_name("cover", identifier, ".jpg"),
            setup.steam_artwork_name("landscape", identifier, ".jpg"),
            setup.steam_artwork_name("hero", identifier, ".png"),
            setup.steam_artwork_name("logo", identifier, ".jpg"),
            setup.steam_artwork_name("icon", identifier, ".jpg")})
        removed = setup.remove_steam_shortcut(library, self.state_file)
        self.assertTrue(removed.ok and removed.changed, removed.message)
        self.assertEqual(list(library.grid().iterdir()), [], "owned JPEG artwork is removed too")

    def test_a_failed_write_rolls_back_every_touched_file(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        before = self.write_catalogue(library, [self.unrelated()])
        journal = Path(str(self.state_file) + ".journal")
        real = setup._atomic_write
        grid_writes = []

        def flaky(path, data):
            destination = Path(path)
            if destination.parent == library.grid():
                grid_writes.append(destination.name)
                if len(grid_writes) == 2:
                    raise OSError("simulated failure")
            return real(path, data)

        with patch.object(setup, "_atomic_write", side_effect=flaky):
            outcome = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file)
        self.assertFalse(outcome.ok)
        self.assertIn("rolled back", outcome.message)
        self.assertEqual(library.catalogue().read_bytes(), before, "the catalogue is restored")
        self.assertEqual(list(library.grid().iterdir()), [], "partially written artwork is removed")
        self.assertFalse(journal.exists(), "a completed rollback removes its journal")
        self.assertFalse(setup.load_steam_state(self.state_file)["entries"])

    def test_a_foreign_catalogue_change_is_refused_and_left_for_review(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        self.write_catalogue(library, [self.unrelated()])
        journal = Path(str(self.state_file) + ".journal")
        real = setup._backup
        foreign = setup.serialize_shortcuts([self.unrelated("9")])

        def tamper(backup_dir, name, data):
            result = real(backup_dir, name, data)
            if name == library.catalogue().name:
                library.catalogue().write_bytes(foreign)
            return result

        with patch.object(setup, "_backup", side_effect=tamper):
            outcome = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file)
        self.assertFalse(outcome.ok)
        self.assertIn("could not be rolled back", outcome.message)
        self.assertEqual(library.catalogue().read_bytes(), foreign, "a third-party change is never overwritten")
        self.assertTrue(journal.exists(), "an unrecoverable journal is kept for review")
        self.assertEqual(list(library.grid().iterdir()), [], "no artwork was written")
        self.assertFalse(setup.load_steam_state(self.state_file)["entries"])

    def test_recovery_completes_rolls_back_and_protects_foreign_files(self):
        library = self.library()
        launcher = self.launcher(library)
        identifier = 4242
        original = self.write_catalogue(library, [self.unrelated()])
        art = library.grid() / setup.steam_artwork_name("icon", identifier)
        art.write_bytes(b"previous art")
        entry = setup._steam_entry_state(setup.steam_key(library.root), library.account, setup.steam_key(launcher),
                                         "WorldOverhaul", identifier, "unused")
        journal = Path(str(self.state_file) + ".journal")
        journal.parent.mkdir(parents=True, exist_ok=True)
        backups = setup.steam_backup_dir(self.state_file)
        catalogue_backup = setup._backup(backups, library.catalogue().name, original)
        art_backup = setup._backup(backups, art.name, b"previous art")
        target_catalogue = setup.serialize_shortcuts([self.unrelated(), setup._steam_entry(
            "1", launcher, launcher.parent, "WorldOverhaul", Path("icon"), identifier)])
        target_art = b"new art"

        def write_journal():
            # The per-user ownership state is a journaled transaction participant.
            previous_state = setup._file_hash(self.state_file)
            merged = setup.load_steam_state(self.state_file)
            setup._record_state_entry(merged, entry)
            document = {"schema": 2, "state": str(self.state_file), "entry": entry,
                        "stateRecord": {
                            "previous": previous_state,
                            "backup": str(setup._backup(backups, self.state_file.name,
                                                        self.state_file.read_bytes()))
                                      if previous_state is not None else None,
                            "document": merged},
                        "files": [
                            {"path": str(library.catalogue()), "previous": hashlib.sha256(original).hexdigest(),
                             "target": hashlib.sha256(target_catalogue).hexdigest(),
                             "backup": str(catalogue_backup)},
                            {"path": str(art), "previous": hashlib.sha256(b"previous art").hexdigest(),
                             "target": hashlib.sha256(target_art).hexdigest(), "backup": str(art_backup)}]}
            journal.write_text(json.dumps(document), encoding="utf-8")

        # Every file already holds our target: the interrupted write is complete.
        library.catalogue().write_bytes(target_catalogue)
        art.write_bytes(target_art)
        write_journal()
        done = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertTrue(done.ok and done.changed, done.message)
        self.assertEqual(len(setup.load_steam_state(self.state_file)["entries"]), 1)
        self.assertFalse(journal.exists())

        # The catalogue already holds our target but the artwork is untouched:
        # restore the saved catalogue and leave the artwork alone.
        library.catalogue().write_bytes(target_catalogue)
        art.write_bytes(b"previous art")
        write_journal()
        rolled = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertTrue(rolled.ok and rolled.changed, rolled.message)
        self.assertEqual(library.catalogue().read_bytes(), original, "the saved catalogue copy is restored")
        self.assertEqual(art.read_bytes(), b"previous art")
        self.assertFalse(journal.exists())

        # A file somebody else rewrote is never touched; the journal stays.
        library.catalogue().write_bytes(b"somebody else's catalogue")
        art.write_bytes(b"previous art")
        write_journal()
        review = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertFalse(review.ok)
        self.assertEqual(library.catalogue().read_bytes(), b"somebody else's catalogue")
        self.assertTrue(journal.exists())

        # A journal naming a different state file is refused, not applied.
        journal.write_text(json.dumps({"schema": 2, "state": str(self.home / "other" / "steam-integration.json"),
                                       "entry": entry, "files": [
                                           {"path": str(library.catalogue()), "previous": "0" * 64,
                                            "target": "1" * 64, "backup": None}]}), encoding="utf-8")
        mismatched = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertFalse(mismatched.ok)
        self.assertIn("different WorldOverhaul state file", mismatched.message)
        self.assertTrue(journal.exists())

    def test_ensure_steam_closed_uses_shutdown_then_a_reverified_force(self):
        library = self.library()
        (library.root / "steam.sh").write_text("#!/bin/sh\n", encoding="utf-8")
        self.assertEqual(setup.steam_shutdown_command(library.root),
                         [str(library.root / "steam.sh"), "-shutdown"])
        self.assertFalse(hasattr(setup, "close_steam"),
                         "neither the normal nor the retry path signals Steam")
        enumeration = [[31, 32], [44], [44]]

        def processes(root):
            self.assertEqual(root, library.root)
            return enumeration.pop(0) if enumeration else []

        with patch.object(setup, "steam_processes", side_effect=processes), \
             patch.object(setup, "request_steam_shutdown") as shutdown, \
             patch.object(setup, "_forceable_steam_pids", side_effect=lambda root, pids: list(pids)), \
             patch.object(setup, "force_close_steam") as force, \
             patch.object(setup, "_wait_steam_gone", side_effect=[False, True]):
            outcome = setup.ensure_steam_closed(library, Answers(choices=[1]))
        self.assertTrue(outcome.closed)
        self.assertTrue(outcome.closed_by_installer)
        shutdown.assert_called_once_with(library.root)
        force.assert_called_once_with(library.root, [44])
        self.assertNotEqual(force.call_args.args[1], [31, 32],
                            "the forced signal re-enumerates instead of reusing stale pids")

        # Skipping leaves the client, the library and any wrapper untouched.
        enumeration[:] = [[41], [41], [41]]
        with patch.object(setup, "steam_processes", side_effect=processes), \
             patch.object(setup, "request_steam_shutdown"), \
             patch.object(setup, "_forceable_steam_pids", return_value=[41]), \
             patch.object(setup, "force_close_steam") as force, \
             patch.object(setup, "_wait_steam_gone", return_value=False):
            skipped = setup.ensure_steam_closed(library, Answers(choices=[2]))
        self.assertFalse(skipped.closed)
        self.assertTrue(skipped.skipped)
        force.assert_not_called()
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"], [])

    def test_integrate_steam_restarts_before_any_launch_on_every_path(self):
        library = self.library()
        launcher = self.launcher(library)
        restarts = []

        def restarted(selected, ui, **kwargs):
            restarts.append(selected.root)
            return setup.SteamLaunchOutcome(True, True, "restarted")

        # The user skipped the integration: no registration is written, but the
        # selected Steam client is still started again before any launch.
        skipped = Answers()
        with patch.object(setup, "ensure_steam_closed",
                          return_value=setup.SteamCloseOutcome(False, True, True)), \
             patch.object(setup, "restart_steam", side_effect=restarted), \
             patch.object(setup, "register_steam_shortcut") as register:
            result = setup.integrate_steam(library, launcher, launcher.parent, skipped, self.state_file)
        register.assert_not_called()
        self.assertTrue(result.ready)
        self.assertEqual(restarts, [library.root])
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"], [])

        # The registration itself failed: the installation still completes and
        # Steam is started again before the caller may launch WorldOverhaul.
        missing = library.root / "WorldOverhaul" / "missing.exe"
        failure = Answers()
        with patch.object(setup, "ensure_steam_closed",
                          return_value=setup.SteamCloseOutcome(True, False, False)), \
             patch.object(setup, "restart_steam", side_effect=restarted):
            failed = setup.integrate_steam(library, missing, missing.parent, failure, self.state_file)
        self.assertTrue(failed.ready)
        self.assertEqual(restarts, [library.root, library.root])
        self.assertTrue(any(notice[1] for notice in failure.notices), "the failure is reported as an error")

    def test_install_does_not_launch_until_steam_readiness_is_confirmed(self):
        game = self.home / "Game" / "SOVIET64.exe"
        game.parent.mkdir(parents=True)
        game.write_bytes(b"game")
        runtime = game.parent / "WorldOverhaul"
        runtime.mkdir()
        (runtime / "worldOverhaul.exe").write_bytes(b"launcher")
        prefix = self.home / "prefix"
        prefix.mkdir()
        (prefix / "system.reg").write_text("WINE REGISTRY Version 2")
        environment = setup.Environment("wine", prefix, game, setup.APP_ID,
                                        wine="/usr/bin/wine", winepath="/usr/bin/winepath")
        library = self.library()
        args = setup.parser().parse_args(["--desktop", "no", "--menu", "no", "--launch", "yes"])
        launches = []

        def start(argv, **kwargs):
            if argv and argv[-1] == "WO-LAUNCH-SENTINEL":
                launches.append(argv)
                return Mock(pid=4242)
            (self.home / "install-msi.log").write_text("MainEngineThread is returning 0")
            return Mock(wait=Mock(return_value=0))

        not_ready = setup.SteamLaunchOutcome(True, False, "Steam's sign-in was not confirmed.")
        ready = setup.SteamLaunchOutcome(True, True, "Steam is running.")

        def run(answers):
            with patch.object(setup, "steam_games", return_value=[]), \
                 patch.object(setup, "choose_environment", return_value=environment), \
                 patch.object(setup, "select_msi", return_value=self.home / "release.msi"), \
                 patch.object(setup, "capture", return_value=(0, "WORLDOVERHAUL_ENVIRONMENT_OK")), \
                 patch.object(subprocess, "Popen", side_effect=start), \
                 patch.object(setup, "choose_steam_library", return_value=library), \
                 patch.object(setup, "integrate_steam", return_value=not_ready), \
                 patch.object(setup, "restart_steam", return_value=ready), \
                 patch.object(setup, "launcher_script", return_value="WO-LAUNCH-SENTINEL"):
                setup.workflow(self.home / "install-linux.sh", args, answers, self.home)

        # Declining the retry leaves Steam unconfirmed, so nothing is launched.
        run(Answers(yes=[True, False]))
        self.assertEqual(launches, [], "WorldOverhaul is not launched while Steam is unconfirmed")
        # Retrying until Steam is ready allows exactly one launch.
        run(Answers(yes=[True, True]))
        self.assertEqual(len(launches), 1)


    def interrupted_registration(self, library, launcher, artwork, crash_on):
        """A real registration interrupted at crash_on(path), leaving its journal."""
        class Crash(RuntimeError):
            pass

        real = setup._atomic_write

        def crash(path, data):
            if crash_on(Path(path)):
                raise Crash("the helper was interrupted")
            return real(path, data)

        with patch.object(setup, "_atomic_write", side_effect=crash):
            with self.assertRaises(Crash):
                setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file)
        return Path(str(self.state_file) + ".journal")

    def test_interrupted_registration_finishes_from_its_real_journal(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        before = self.write_catalogue(library, [self.unrelated()])
        journal = self.interrupted_registration(library, launcher, artwork,
                                                lambda path: path == self.state_file)
        self.assertTrue(journal.exists(), "the interrupted write left its journal")
        self.assertNotEqual(library.catalogue().read_bytes(), before, "the catalogue holds our write")
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"], [], "the state was not written")
        done = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertTrue(done.ok and done.changed, done.message)
        recorded = setup.load_steam_state(self.state_file)["entries"]
        self.assertEqual(len(recorded), 1)
        self.assertFalse(journal.exists())
        entries = setup.parse_shortcuts(library.catalogue().read_bytes())
        self.assertTrue(any(self.appid_of(item) == recorded[0]["id"] for item in entries))

    def test_interrupted_registration_rolls_back_its_real_journal(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        before = self.write_catalogue(library, [self.unrelated()])
        written = []

        def crash_on(path):
            if path.parent == library.grid():
                written.append(path.name)
                return len(written) == 2
            return False

        journal = self.interrupted_registration(library, launcher, artwork, crash_on)
        self.assertTrue(journal.exists())
        self.assertEqual(len(written), 2, "the first artwork slot was written before the failure")
        rolled = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertTrue(rolled.ok, rolled.message)
        self.assertIn("rolled back", rolled.message)
        self.assertEqual(library.catalogue().read_bytes(), before, "the catalogue is restored")
        self.assertEqual(list(library.grid().iterdir()), [], "partially written artwork is removed")
        self.assertFalse(self.state_file.exists(), "the state was never created")
        self.assertFalse(journal.exists())

    def test_recovery_refuses_a_recorded_file_somebody_else_deleted(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        self.write_catalogue(library, [self.unrelated()])
        journal = self.interrupted_registration(library, launcher, artwork,
                                                lambda path: path == self.state_file)
        library.catalogue().unlink()
        left = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertFalse(left.ok, left.message)
        self.assertIn("deleted", left.message)
        self.assertFalse(library.catalogue().exists(), "the deletion is never papered over")
        self.assertTrue(journal.exists(), "a foreign deletion keeps the journal for review")

    def test_recovery_refuses_an_ownership_state_somebody_else_changed(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        journal = self.interrupted_registration(library, launcher, artwork,
                                                lambda path: path == self.state_file)
        setup.save_steam_state(self.state_file, {"schemaVersion": 1, "entries": [
            {"root": "somebody", "account": "else", "launcher": "elsewhere", "id": 1}]})
        foreign = setup.load_steam_state(self.state_file)["entries"]
        left = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertFalse(left.ok, left.message)
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"], foreign,
                         "a state somebody else wrote is never overwritten")
        self.assertTrue(journal.exists())

    def test_recovery_preflights_every_backup_before_any_rollback(self):
        library = self.library()
        launcher = self.launcher(library)
        identifier = 4242
        self.write_catalogue(library, [self.unrelated()])
        cover = library.grid() / setup.steam_artwork_name("cover", identifier)
        hero = library.grid() / setup.steam_artwork_name("hero", identifier)
        logo = library.grid() / setup.steam_artwork_name("logo", identifier)
        cover.write_bytes(b"new cover")
        hero.write_bytes(b"new hero")
        logo.write_bytes(b"old logo")
        entry = setup._steam_entry_state(setup.steam_key(library.root), library.account, setup.steam_key(launcher),
                                         "WorldOverhaul", identifier, "unused")
        backups = setup.steam_backup_dir(self.state_file)
        cover_backup = setup._backup(backups, cover.name, b"old cover")
        hero_backup = setup._backup(backups, hero.name, b"old hero")
        document = {"schema": 2, "state": str(self.state_file), "entry": entry,
                    "stateRecord": {"previous": None, "backup": None,
                                    "document": {"schemaVersion": 1, "entries": []}},
                    "files": [
                        {"path": str(cover), "previous": hashlib.sha256(b"old cover").hexdigest(),
                         "target": hashlib.sha256(b"new cover").hexdigest(), "backup": str(cover_backup)},
                        {"path": str(hero), "previous": hashlib.sha256(b"old hero").hexdigest(),
                         "target": hashlib.sha256(b"new hero").hexdigest(), "backup": str(hero_backup)},
                        {"path": str(logo), "previous": hashlib.sha256(b"old logo").hexdigest(),
                         "target": hashlib.sha256(b"new logo").hexdigest(), "backup": str(hero_backup)}]}
        journal = Path(str(self.state_file) + ".journal")
        journal.parent.mkdir(parents=True, exist_ok=True)
        journal.write_text(json.dumps(document), encoding="utf-8")
        hero_backup.unlink()
        left = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertFalse(left.ok, left.message)
        self.assertIn("backup", left.message)
        self.assertEqual(cover.read_bytes(), b"new cover",
                         "an earlier file is not restored when a later backup is missing")
        self.assertEqual(hero.read_bytes(), b"new hero")
        self.assertEqual(logo.read_bytes(), b"old logo", "an unchanged file stays untouched")
        self.assertTrue(journal.exists())

    def test_recovery_refuses_while_steam_is_running(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        self.write_catalogue(library, [self.unrelated()])
        journal = self.interrupted_registration(library, launcher, artwork,
                                                lambda path: path == self.state_file)
        after = library.catalogue().read_bytes()
        with patch.object(setup, "steam_processes", return_value=[1234]):
            left = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertFalse(left.ok, left.message)
        self.assertIn("Steam is running", left.message)
        self.assertEqual(library.catalogue().read_bytes(), after, "nothing is written while Steam runs")
        self.assertTrue(journal.exists())
        self.assertFalse(self.state_file.exists())

    def test_recovery_rejects_foreign_users_grid_paths_and_links(self):
        library = self.library(accounts=("4242", "9999"))
        launcher = self.launcher(library)
        entry = setup._steam_entry_state(setup.steam_key(library.root), library.account, setup.steam_key(launcher),
                                         "WorldOverhaul", 4242, "unused")
        other = library.root / "userdata" / "9999" / "config" / "grid"
        foreign = other / setup.steam_artwork_name("icon", 4242)
        foreign.write_bytes(b"somebody else's icon")
        document = {"schema": 2, "state": str(self.state_file), "entry": entry,
                    "stateRecord": {"previous": None, "backup": None,
                                    "document": {"schemaVersion": 1, "entries": []}},
                    "files": [{"path": str(foreign), "previous": None,
                               "target": hashlib.sha256(foreign.read_bytes()).hexdigest(), "backup": None}]}
        journal = Path(str(self.state_file) + ".journal")
        journal.parent.mkdir(parents=True, exist_ok=True)
        journal.write_text(json.dumps(document), encoding="utf-8")
        refused = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertFalse(refused.ok, refused.message)
        self.assertTrue(journal.exists())
        self.assertEqual(foreign.read_bytes(), b"somebody else's icon",
                         "another Steam user's grid file is never removed")

        real = self.home / "real-shortcuts.vdf"
        real.write_bytes(setup.serialize_shortcuts([self.unrelated()]))
        library.catalogue().parent.mkdir(parents=True, exist_ok=True)
        try:
            os.symlink(real, library.catalogue())
        except (OSError, NotImplementedError, AttributeError):
            return
        document["files"] = [{"path": str(library.catalogue()), "previous": None,
                              "target": hashlib.sha256(real.read_bytes()).hexdigest(), "backup": None}]
        journal.write_text(json.dumps(document), encoding="utf-8")
        linked = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertFalse(linked.ok, linked.message)
        self.assertTrue(journal.exists(), "a linked catalogue is refused, not followed")
        self.assertEqual(real.read_bytes(), setup.serialize_shortcuts([self.unrelated()]))

    def interrupted_removal(self, library, launcher, crash_on):
        """Register a shortcut, then interrupt its real removal at crash_on(path).

        Returns the leftover journal and the pre-removal snapshot of everything
        the interrupted removal was allowed to touch.
        """
        class Crash(RuntimeError):
            pass

        self.write_catalogue(library, [self.unrelated()])
        registered = setup.register_steam_shortcut(library, launcher, launcher.parent, self.artwork(), self.state_file)
        self.assertTrue(registered.ok, registered.message)
        before = {"catalogue": library.catalogue().read_bytes(),
                  "grid": {path.name: path.read_bytes() for path in library.grid().iterdir()},
                  "state": self.state_file.read_bytes()}
        real = setup._remove_owned_file

        def crash(path, expected):
            if crash_on(Path(path)):
                raise Crash("the helper was interrupted")
            return real(path, expected)

        with patch.object(setup, "_remove_owned_file", side_effect=crash):
            with self.assertRaises(Crash):
                setup.remove_steam_shortcut(library, self.state_file)
        return Path(str(self.state_file) + ".journal"), before

    def test_interrupted_removal_finishes_from_its_real_journal(self):
        library = self.library()
        launcher = self.launcher(library)
        self.write_catalogue(library, [self.unrelated()])
        self.assertTrue(setup.register_steam_shortcut(library, launcher, launcher.parent, self.artwork(),
                                                      self.state_file).ok)
        identifier = setup.load_steam_state(self.state_file)["entries"][0]["id"]
        real = setup._atomic_write

        def crash(path, data):
            if Path(path) == self.state_file:
                raise RuntimeError("the helper was interrupted")
            return real(path, data)

        with patch.object(setup, "_atomic_write", side_effect=crash):
            with self.assertRaises(RuntimeError):
                setup.remove_steam_shortcut(library, self.state_file)
        journal = Path(str(self.state_file) + ".journal")
        self.assertTrue(journal.exists(), "the interrupted removal left its journal")
        document = json.loads(journal.read_text(encoding="utf-8"))
        self.assertEqual(document["operation"], "remove")
        self.assertEqual([item["target"] is None for item in document["files"]],
                         [False] + [True] * len(setup.STEAM_ARTWORK))
        self.assertEqual(document["stateRecord"]["document"]["entries"], [])
        self.assertEqual(list(library.grid().iterdir()), [], "the artwork was dropped before the failure")
        self.assertFalse(any(self.appid_of(item) == identifier
                             for item in setup.parse_shortcuts(library.catalogue().read_bytes())))
        self.assertEqual(len(setup.load_steam_state(self.state_file)["entries"]), 1,
                         "the ownership record still names the removed shortcut")
        done = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertTrue(done.ok and done.changed, done.message)
        self.assertIn("removal", done.message)
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"], [])
        self.assertFalse(journal.exists())
        self.assertEqual(len(setup.parse_shortcuts(library.catalogue().read_bytes())), 1)

    def test_interrupted_removal_rolls_back_its_real_journal(self):
        library = self.library()
        launcher = self.launcher(library)
        seen = []

        def crash_on(path):
            seen.append(path.name)
            return len(seen) == 2

        journal, before = self.interrupted_removal(library, launcher, crash_on)
        self.assertEqual(len(seen), 2, "the first artwork file was dropped before the failure")
        self.assertTrue(journal.exists())
        self.assertEqual(len(list(library.grid().iterdir())), len(setup.STEAM_ARTWORK) - 1)
        rolled = setup.recover_steam_write(journal, expected_state=self.state_file, allowed_root=library.root)
        self.assertTrue(rolled.ok and rolled.changed, rolled.message)
        self.assertIn("rolled back", rolled.message)
        self.assertEqual(library.catalogue().read_bytes(), before["catalogue"], "the recorded catalogue is restored")
        self.assertEqual({path.name: path.read_bytes() for path in library.grid().iterdir()}, before["grid"],
                         "the dropped artwork is restored from its backup")
        self.assertEqual(self.state_file.read_bytes(), before["state"], "the ownership record is untouched")
        self.assertFalse(journal.exists())

    def test_removal_refuses_while_steam_is_running_or_reopens(self):
        library = self.library()
        launcher = self.launcher(library)
        self.write_catalogue(library, [self.unrelated()])
        self.assertTrue(setup.register_steam_shortcut(library, launcher, launcher.parent, self.artwork(),
                                                      self.state_file).ok)
        before = {"catalogue": library.catalogue().read_bytes(),
                  "grid": {path.name: path.read_bytes() for path in library.grid().iterdir()},
                  "state": self.state_file.read_bytes()}
        journal = Path(str(self.state_file) + ".journal")
        with patch.object(setup, "steam_processes", return_value=[1234]):
            refused = setup.remove_steam_shortcut(library, self.state_file)
        self.assertFalse(refused.ok, refused.message)
        self.assertIn("Steam is running", refused.message)
        self.assertEqual(library.catalogue().read_bytes(), before["catalogue"])
        self.assertEqual({path.name: path.read_bytes() for path in library.grid().iterdir()}, before["grid"])
        self.assertEqual(self.state_file.read_bytes(), before["state"])
        self.assertFalse(journal.exists(), "a refused preflight writes no journal at all")
        calls = []

        def processes(root):
            calls.append(root)
            return [] if len(calls) == 1 else [1234]

        with patch.object(setup, "steam_processes", side_effect=processes):
            reopened = setup.remove_steam_shortcut(library, self.state_file)
        self.assertFalse(reopened.ok, reopened.message)
        self.assertIn("Steam started", reopened.message)
        self.assertEqual(library.catalogue().read_bytes(), before["catalogue"],
                         "a client reopening before the commit writes nothing")
        self.assertEqual({path.name: path.read_bytes() for path in library.grid().iterdir()}, before["grid"])
        self.assertEqual(self.state_file.read_bytes(), before["state"])
        self.assertTrue(journal.exists(), "the uncommitted journal is kept rather than half-applied")

    def test_removal_refuses_a_foreign_change_before_the_commit(self):
        library = self.library()
        launcher = self.launcher(library)
        self.write_catalogue(library, [self.unrelated()])
        self.assertTrue(setup.register_steam_shortcut(library, launcher, launcher.parent, self.artwork(),
                                                      self.state_file).ok)
        recorded = setup.load_steam_state(self.state_file)["entries"]
        journal = Path(str(self.state_file) + ".journal")
        real = setup._atomic_write
        before = library.catalogue().read_bytes()
        grid = {path.name: path.read_bytes() for path in library.grid().iterdir()}
        foreign_state = json.dumps({"schemaVersion": 1, "entries": [
            {"root": "somebody", "account": "else", "launcher": "elsewhere", "id": 1}]},
            indent=2, sort_keys=True).encode("utf-8")

        def tamper_state(path, data):
            if Path(path) == journal:
                result = real(path, data)
                self.state_file.write_bytes(foreign_state)
                return result
            return real(path, data)

        with patch.object(setup, "_atomic_write", side_effect=tamper_state):
            refused = setup.remove_steam_shortcut(library, self.state_file)
        self.assertFalse(refused.ok, refused.message)
        self.assertIn("state file changed", refused.message)
        self.assertEqual(library.catalogue().read_bytes(), before, "a foreign state stops the removal first")
        self.assertEqual({path.name: path.read_bytes() for path in library.grid().iterdir()}, grid)
        self.assertEqual(self.state_file.read_bytes(), foreign_state)
        self.assertTrue(journal.exists())
        # A direct removal refuses a pending journal rather than overwriting it,
        # so the leftover record is cleared before the isolated artwork check.
        journal.unlink()
        self.state_file.write_bytes(json.dumps({"schemaVersion": 1, "entries": recorded}, indent=2,
                                               sort_keys=True).encode("utf-8"))
        artwork = next(path for path in library.grid().iterdir())

        def tamper_artwork(path, data):
            if Path(path) == journal:
                result = real(path, data)
                artwork.write_bytes(b"somebody else's artwork")
                return result
            return real(path, data)

        with patch.object(setup, "_atomic_write", side_effect=tamper_artwork):
            refused = setup.remove_steam_shortcut(library, self.state_file)
        self.assertFalse(refused.ok, refused.message)
        self.assertIn("Steam changed", refused.message)
        self.assertEqual(library.catalogue().read_bytes(), before, "no Steam file is touched before the recheck")
        self.assertEqual(artwork.read_bytes(), b"somebody else's artwork", "a foreign artwork file is preserved")
        self.assertTrue(journal.exists())

    def test_removal_clears_a_record_whose_shortcut_is_already_gone(self):
        library = self.library()
        launcher = self.launcher(library)
        self.write_catalogue(library, [self.unrelated()])
        self.assertTrue(setup.register_steam_shortcut(library, launcher, launcher.parent, self.artwork(),
                                                      self.state_file).ok)
        # The player removed the shortcut and its artwork in Steam first: only the
        # ownership record is left to clear, and the removal still journals it.
        leftover = self.write_catalogue(library, [self.unrelated()])
        for path in library.grid().iterdir():
            path.unlink()
        removed = setup.remove_steam_shortcut(library, self.state_file)
        self.assertTrue(removed.ok, removed.message)
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"], [])
        self.assertEqual(library.catalogue().read_bytes(), leftover)
        self.assertFalse(Path(str(self.state_file) + ".journal").exists())

    def test_a_state_changed_during_registration_is_preserved_at_each_recheck(self):
        artwork = self.artwork()
        foreign = json.dumps({"schemaVersion": 1, "entries": [
            {"root": "somebody", "account": "else", "launcher": "elsewhere", "id": 1}]},
            indent=2, sort_keys=True).encode("utf-8")
        for case in ("after-load", "before-the-journal", "before-the-record"):
            with self.subTest(case=case):
                library = self.library(name="Steam library " + case)
                launcher = self.launcher(library)
                state_file = self.home / "state" / case / "steam-integration.json"
                journal = Path(str(state_file) + ".journal")
                catalogue = self.write_catalogue(library, [self.unrelated()])
                real_write, real_backup, real_load = setup._atomic_write, setup._backup, setup.load_steam_state
                backups_before = (sorted(path.name for path in setup.steam_backup_dir(state_file).iterdir())
                                  if setup.steam_backup_dir(state_file).is_dir() else [])

                def write(path, data, case=case, real=real_write, journal=journal, state_file=state_file):
                    result = real(path, data)
                    if case == "before-the-record" and Path(path) == journal:
                        state_file.parent.mkdir(parents=True, exist_ok=True)
                        state_file.write_bytes(foreign)
                    return result

                def backup(backup_dir, name, data, case=case, real=real_backup, library=library,
                           state_file=state_file):
                    result = real(backup_dir, name, data)
                    if case == "before-the-journal" and name == library.catalogue().name:
                        state_file.parent.mkdir(parents=True, exist_ok=True)
                        state_file.write_bytes(foreign)
                    return result

                def load(path, case=case, real=real_load, state_file=state_file):
                    result = real(path)
                    if case == "after-load":
                        state_file.parent.mkdir(parents=True, exist_ok=True)
                        state_file.write_bytes(foreign)
                    return result

                with patch.object(setup, "_atomic_write", side_effect=write), \
                     patch.object(setup, "_backup", side_effect=backup), \
                     patch.object(setup, "load_steam_state", side_effect=load):
                    refused = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, state_file)
                self.assertFalse(refused.ok, refused.message)
                self.assertIn("state file changed", refused.message, case)
                self.assertEqual(state_file.read_bytes(), foreign,
                                 "the state written mid-transaction is preserved " + case)
                self.assertEqual(journal.exists(), case == "before-the-record",
                                 "a refused recheck writes no journal " + case)
                if case == "after-load":
                    backups_after = (sorted(path.name for path in setup.steam_backup_dir(state_file).iterdir())
                                     if setup.steam_backup_dir(state_file).is_dir() else [])
                    self.assertEqual(backups_after, backups_before,
                                     "nothing is planned or backed up before the state is confirmed")
                if case != "before-the-record":
                    self.assertEqual(library.catalogue().read_bytes(), catalogue, case)
                    self.assertEqual(list(library.grid().iterdir()), [], case)

    def test_a_state_changed_during_a_removal_is_preserved_at_each_recheck(self):
        foreign = json.dumps({"schemaVersion": 1, "entries": [
            {"root": "somebody", "account": "else", "launcher": "elsewhere", "id": 1}]},
            indent=2, sort_keys=True).encode("utf-8")
        for case in ("after-load", "before-the-journal", "before-the-record"):
            with self.subTest(case=case):
                library = self.library(name="Steam removal " + case)
                launcher = self.launcher(library)
                state_file = self.home / "state" / ("removal-" + case) / "steam-integration.json"
                self.write_catalogue(library, [self.unrelated()])
                self.assertTrue(setup.register_steam_shortcut(library, launcher, launcher.parent, self.artwork(),
                                                              state_file).ok)
                journal = Path(str(state_file) + ".journal")
                catalogue = library.catalogue().read_bytes()
                grid = {path.name: path.read_bytes() for path in library.grid().iterdir()}
                real_write, real_backup, real_load = setup._atomic_write, setup._backup, setup.load_steam_state
                backups_before = (sorted(path.name for path in setup.steam_backup_dir(state_file).iterdir())
                                  if setup.steam_backup_dir(state_file).is_dir() else [])

                def write(path, data, case=case, real=real_write, library=library, state_file=state_file):
                    result = real(path, data)
                    if case == "before-the-record" and Path(path) == library.catalogue():
                        state_file.write_bytes(foreign)
                    return result

                def backup(backup_dir, name, data, case=case, real=real_backup, library=library,
                           state_file=state_file):
                    result = real(backup_dir, name, data)
                    if case == "before-the-journal" and name == library.catalogue().name:
                        state_file.write_bytes(foreign)
                    return result

                def load(path, case=case, real=real_load, state_file=state_file):
                    result = real(path)
                    if case == "after-load":
                        state_file.write_bytes(foreign)
                    return result

                with patch.object(setup, "_atomic_write", side_effect=write), \
                     patch.object(setup, "_backup", side_effect=backup), \
                     patch.object(setup, "load_steam_state", side_effect=load):
                    refused = setup.remove_steam_shortcut(library, state_file)
                self.assertFalse(refused.ok, refused.message)
                self.assertIn("state file changed", refused.message, case)
                self.assertEqual(state_file.read_bytes(), foreign,
                                 "the state written mid-removal is preserved " + case)
                self.assertEqual(journal.exists(), case == "before-the-record",
                                 "a refused recheck writes no journal " + case)
                if case == "after-load":
                    backups_after = (sorted(path.name for path in setup.steam_backup_dir(state_file).iterdir())
                                     if setup.steam_backup_dir(state_file).is_dir() else [])
                    self.assertEqual(backups_after, backups_before,
                                     "nothing is planned or backed up before the state is confirmed")
                if case != "before-the-record":
                    self.assertEqual(library.catalogue().read_bytes(), catalogue, case)
                    self.assertEqual({path.name: path.read_bytes() for path in library.grid().iterdir()}, grid, case)

    def test_cleanup_recovers_an_interrupted_write_before_removing(self):
        library = self.library()
        launcher = self.launcher(library)
        seen = []

        def crash_on(path):
            seen.append(path.name)
            return len(seen) == 2

        journal, before = self.interrupted_removal(library, launcher, crash_on)
        self.assertTrue(journal.exists(), "the interrupted removal left its journal")
        observed = []
        real_remove = setup.remove_steam_shortcut

        def remove(library_, state_file_, launcher_=None):
            observed.append({"journal": journal.exists(),
                             "catalogue": library_.catalogue().read_bytes(),
                             "grid": {path.name: path.read_bytes() for path in library_.grid().iterdir()}})
            return real_remove(library_, state_file_, launcher_)

        ui = Answers()
        with patch.object(setup, "steam_processes", return_value=[]), \
             patch.object(setup, "remove_steam_shortcut", side_effect=remove):
            complete = setup.cleanup_steam(self.state_file, ui)
        self.assertTrue(complete, [notice for notice in ui.notices])
        self.assertEqual(len(observed), 1)
        self.assertFalse(observed[0]["journal"], "the journal is finished before the removal")
        self.assertEqual(observed[0]["catalogue"], before["catalogue"],
                         "the interrupted removal was rolled back before the removal ran")
        self.assertEqual(observed[0]["grid"], before["grid"],
                         "the dropped artwork was restored before the removal ran")
        self.assertFalse(journal.exists())
        self.assertEqual(setup.load_steam_state(self.state_file)["entries"], [])
        self.assertEqual([self.appid_of(item) for item in setup.parse_shortcuts(library.catalogue().read_bytes())],
                         [99], "the rolled-back catalogue is then removed from cleanly")
        self.assertEqual(list(library.grid().iterdir()), [], "the shortcut is gone after the rerun")

    def test_register_and_removal_refuse_a_pending_journal(self):
        library = self.library()
        launcher = self.launcher(library)
        artwork = self.artwork()
        catalogue = self.write_catalogue(library, [self.unrelated()])
        journal = Path(str(self.state_file) + ".journal")
        journal.parent.mkdir(parents=True, exist_ok=True)
        pending = b'{"schema": 2, "state": "pending"}'
        journal.write_bytes(pending)
        registered = setup.register_steam_shortcut(library, launcher, launcher.parent, artwork, self.state_file)
        self.assertFalse(registered.ok, registered.message)
        self.assertIn("interrupted", registered.message)
        removed = setup.remove_steam_shortcut(library, self.state_file)
        self.assertFalse(removed.ok, removed.message)
        self.assertIn("interrupted", removed.message)
        self.assertEqual(journal.read_bytes(), pending, "the pending journal is never overwritten")
        self.assertEqual(library.catalogue().read_bytes(), catalogue, "nothing was written")
        self.assertEqual(list(library.grid().iterdir()), [])
        self.assertFalse(self.state_file.exists(), "no ownership record is written over a pending journal")

    def test_normal_close_only_asks_steam_to_shut_itself_down(self):
        library = self.library()
        (library.root / "steam.sh").write_text("#!/bin/sh\n", encoding="utf-8")
        self.assertFalse(hasattr(setup, "close_steam"), "the normal path never signals Steam")
        with patch.object(setup, "steam_processes", return_value=[7, 8]), \
             patch.object(setup, "request_steam_shutdown") as shutdown, \
             patch.object(setup, "_wait_steam_gone", return_value=True), \
             patch.object(setup, "_signal_process") as signal_process:
            outcome = setup.ensure_steam_closed(library, Answers())
        self.assertTrue(outcome.closed and outcome.closed_by_installer)
        shutdown.assert_called_once_with(library.root)
        signal_process.assert_not_called()

        # The retry choice is graceful only as well.
        with patch.object(setup, "steam_processes", return_value=[9]), \
             patch.object(setup, "request_steam_shutdown") as shutdown, \
             patch.object(setup, "_forceable_steam_pids", return_value=[]), \
             patch.object(setup, "_wait_steam_gone", side_effect=[False, True]), \
             patch.object(setup, "_signal_process") as signal_process:
            retried = setup.ensure_steam_closed(library, Answers(choices=[0]))
        self.assertTrue(retried.closed)
        self.assertEqual(shutdown.call_count, 1, "retry waits for the already-requested shutdown")
        signal_process.assert_not_called()

    def test_force_close_signals_only_a_reverified_pidfd_bound_process(self):
        library = self.library()
        # Windows has no SIGKILL, so the force path is exercised with the plain
        # number the real helper would send there; the identity checks below are
        # the behaviour under test, not the platform's signal table.
        kill_signal = getattr(setup.signal, "SIGKILL", 9)
        # Without a usable pidfd nothing is signalled; there is no raw os.kill.
        with patch.object(setup.os, "pidfd_open", None, create=True), \
             patch.object(setup.os, "kill") as kill:
            self.assertFalse(setup._signal_process(library.root, 7, kill_signal))
            kill.assert_not_called()

        # An identity that cannot be read is refused before any handle is opened.
        with patch.object(setup, "_named_steam_identity", return_value=(0, 12345)), \
             patch.object(setup, "_process_identity", return_value=None), \
             patch.object(setup.os, "pidfd_open", create=True) as opener, \
             patch.object(setup.signal, "pidfd_send_signal", create=True), \
             patch.object(setup.os, "kill") as kill:
            self.assertFalse(setup._signal_process(library.root, 7, kill_signal))
        opener.assert_not_called()
        kill.assert_not_called()

        identity = (0, 12345, "/usr/bin/steam")
        with patch.object(setup.os, "pidfd_open", create=True, return_value=71), \
             patch.object(setup, "_named_steam_identity", return_value=identity[:2]), \
             patch.object(setup.signal, "pidfd_send_signal", create=True) as sender, \
             patch.object(setup, "_process_identity", side_effect=[identity, identity]), \
             patch.object(setup.os, "close") as closer, \
             patch.object(setup.os, "kill") as kill:
            self.assertTrue(setup._signal_process(library.root, 7, kill_signal))
        sender.assert_called_once_with(71, kill_signal)
        closer.assert_called_once_with(71)
        kill.assert_not_called()

        # The pid was recycled between the check and the handle: refuse it.
        with patch.object(setup.os, "pidfd_open", create=True, return_value=72), \
             patch.object(setup, "_named_steam_identity", return_value=identity[:2]), \
             patch.object(setup.signal, "pidfd_send_signal", create=True) as sender, \
             patch.object(setup, "_process_identity",
                          side_effect=[identity, (identity[0], 99999, identity[2])]), \
             patch.object(setup.os, "close") as closer, \
             patch.object(setup.os, "kill") as kill:
            self.assertFalse(setup._signal_process(library.root, 7, kill_signal))
        sender.assert_not_called()
        closer.assert_called_once_with(72)
        kill.assert_not_called()

        # The guided force choice signals only the freshly re-verified pids.
        sent = []

        def record(root, pid, sig):
            sent.append((pid, sig))
            return True

        with patch.object(setup, "signal", Mock(SIGKILL=kill_signal)), \
             patch.object(setup, "steam_processes", return_value=[31, 32]), \
             patch.object(setup, "_forceable_steam_pids", return_value=[31, 32]), \
             patch.object(setup, "_signal_process", side_effect=record), \
             patch.object(setup, "request_steam_shutdown"), \
             patch.object(setup, "_wait_steam_gone", side_effect=[False, True]):
            forced = setup.ensure_steam_closed(library, Answers(choices=[1]))
        self.assertTrue(forced.closed)
        self.assertEqual(sent, [(31, kill_signal), (32, kill_signal)])

    def test_a_game_under_the_steam_root_is_never_the_client(self):
        root = self.home / "Steam client"
        (root / "steamapps" / "common" / "Some Game").mkdir(parents=True)
        game = str(root / "steamapps" / "common" / "Some Game" / "some-game")
        # The client's own front ends below the selected root still match ...
        self.assertTrue(setup._steam_process_matches(root, str(root / "steam"), []))
        self.assertTrue(setup._steam_process_matches(root, str(root / "linux64" / "steam"), []))
        # ... but a game installed under the same root never does, ...
        self.assertFalse(setup._steam_process_matches(root, game, [game.encode("utf-8")]))
        self.assertFalse(setup._steam_process_matches(root, "/usr/bin/wine", [game.encode("utf-8")]))
        # ... and neither is an unrelated program that merely names the root.
        self.assertFalse(setup._steam_process_matches(root, "/usr/bin/echo", [str(root).encode("utf-8")]))

    def test_named_client_discovery_checks_uid_name_liveness_and_start_time(self):
        def stat_text(name="steam", state="S", start="12345"):
            return "7 ({}) {}\n".format(name, " ".join([state] + ["0"] * 18 + [start]))

        with patch.object(setup.os, "getuid", create=True, return_value=1000), \
             patch.object(Path, "stat", return_value=Mock(st_uid=1000)) as stat, \
             patch.object(Path, "read_text", return_value=stat_text()) as read:
            self.assertEqual(self.named_process_identity(7), (1000, 12345))
            stat.return_value = Mock(st_uid=1001)
            self.assertIsNone(self.named_process_identity(7), "another user's Steam is excluded")
            stat.return_value = Mock(st_uid=1000)
            for contents in (stat_text(name="some-game"), stat_text(state="Z"),
                             stat_text(state="X"), stat_text(state="x"), stat_text(start="invalid"), "bad stat"):
                read.return_value = contents
                self.assertIsNone(self.named_process_identity(7))
            read.side_effect = PermissionError("fixture proc entry is inaccessible")
            self.assertIsNone(self.named_process_identity(7), "an unrelated unreadable proc entry is not invented as Steam")

    def test_force_eligibility_requires_stable_named_and_executable_identities(self):
        root = self.library().root
        named = (1000, 12345)
        full = (1000, 12345, "/usr/bin/steam")
        for case, names, details, eligible in (
                ("stable", [named, named], [full, full], [7]),
                ("named pid reused", [named, (1000, 99999)], [full], []),
                ("exe pid reused", [named, named], [full, (1000, 99999, full[2])], []),
                ("exe inaccessible", [named], ["unknown"], [])):
            with self.subTest(case=case), \
                 patch.object(setup, "_named_steam_identity", side_effect=names), \
                 patch.object(setup, "_process_identity", side_effect=details), \
                 patch.object(setup.os, "pidfd_open", create=True, return_value=71) as opener, \
                 patch.object(setup.signal, "pidfd_send_signal", create=True) as sender, \
                 patch.object(setup.os, "close") as closer, \
                 patch.object(setup.os, "kill") as kill:
                self.assertEqual(setup._forceable_steam_pids(root, [7]), eligible)
                if case == "exe inaccessible":
                    opener.assert_not_called()
                    closer.assert_not_called()
                else:
                    opener.assert_called_once_with(7)
                    closer.assert_called_once_with(71)
                sender.assert_not_called()
                kill.assert_not_called()

    def test_a_named_client_blocks_writes_without_executable_access(self):
        library = self.library()

        def named_identity(pid):
            return (0, 12345) if pid == 2 else None

        with patch.object(setup.sys, "platform", "linux"), \
             patch.object(setup.os, "getuid", create=True, return_value=0), \
             patch.object(setup.os, "listdir", return_value=["1", "2", "self"]), \
             patch.object(setup, "_named_steam_identity", side_effect=named_identity), \
             patch.object(setup, "_process_identity", return_value="unknown") as detailed:
            listing = setup.steam_processes(library.root)
        self.assertEqual(list(listing), [2], "a live process named steam remains visible without exe access")
        detailed.assert_not_called()
        with patch.object(setup, "steam_processes", return_value=listing), \
             patch.object(setup, "request_steam_shutdown") as shutdown, \
             patch.object(setup, "_wait_steam_gone", return_value=False), \
             patch.object(setup, "_forceable_steam_pids", return_value=[]), \
             patch.object(setup, "force_close_steam") as force:
            self.assertFalse(setup.steam_confirmed_closed(library.root),
                             "a named Steam process is never evidence that Steam is closed")
            answers = Answers(choices=[1])
            outcome = setup.ensure_steam_closed(library, answers)
        self.assertFalse(outcome.closed)
        self.assertTrue(outcome.skipped)
        self.assertEqual(answers.questions[0][1], ["Wait another 30 seconds", "Skip Steam integration"])
        shutdown.assert_called_once_with(library.root)
        force.assert_not_called()


if __name__ == "__main__":
    unittest.main(verbosity=2)
