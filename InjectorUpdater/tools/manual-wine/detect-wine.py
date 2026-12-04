#!/usr/bin/env python3
"""Discover the open launcher's Wine context; never guess a Proton prefix."""
import json
import os
from pathlib import Path
import sys

RUNTIME_ENV = ('LD_LIBRARY_PATH', 'WINEDLLPATH', 'WINEDLLOVERRIDES',
               'WINESERVER', 'WINELOADER', 'WINEARCH', 'WINEESYNC', 'WINEFSYNC',
               'WINE_DISABLE_KERNEL_WRITEWATCH', 'WINEFSYNC_FUTEX2',
               'STEAM_COMPAT_DATA_PATH', 'STEAM_COMPAT_CLIENT_INSTALL_PATH')

def choose_runner(env, executable):
    # WINELOADER can name a protontricks shell wrapper rather than the Wine
    # binary actually hosting the launcher. Prefer that process's executable.
    candidates = [executable, env.get('WINELOADER', '')]
    for candidate in candidates:
        if candidate.endswith('-preloader'):
            candidate = candidate[:-len('-preloader')]
        if candidate and Path(candidate).name in ('wine', 'wine64') and os.access(candidate, os.X_OK):
            return str(Path(candidate).resolve())
    raise ValueError('The running launcher Wine runner is not accessible from this terminal.')

def detect(proc=Path('/proc')):
    matches = []
    errors = []
    for entry in proc.iterdir():
        if not entry.name.isdigit():
            continue
        paths = []
        try:
            if entry.stat().st_uid != os.getuid():
                continue
            # The loaded PE mapping supplies the actual Unix installation path,
            # including when Wine called it S: or Z: or used a relative command.
            paths = []
            for line in (entry/'maps').read_text().splitlines():
                fields = line.split(None, 5)
                if len(fields) == 6 and Path(fields[5]).name.lower() == 'worldoverhaul.exe':
                    paths.append(Path(fields[5].replace('\\040', ' ')).resolve())
            paths = set(paths)
            if not paths:
                continue
            if len(paths) != 1:
                raise ValueError('Multiple launcher mappings in one process.')
            install = next(iter(paths)).parent
            env = dict(part.split('=', 1) for part in (entry/'environ').read_bytes().decode(errors='surrogateescape').split('\0') if '=' in part)
            prefix = env.get('WINEPREFIX')
            if not prefix and env.get('STEAM_COMPAT_DATA_PATH'):
                prefix = str(Path(env['STEAM_COMPAT_DATA_PATH'])/'pfx')
            if not prefix:
                prefix = str(Path(env.get('HOME', str(Path.home())))/'.wine')
            prefix = str(Path(prefix).resolve())
            if not (Path(prefix)/'dosdevices').is_dir():
                raise ValueError('Detected Wine prefix is inaccessible: '+prefix)
            runner = choose_runner(env, str((entry/'exe').resolve()))
            if not (install/'worldoverhaul_updater.exe').is_file():
                raise ValueError('Updater is missing from '+str(install))
            context = {'install': str(install), 'runner': runner, 'linux_pid': int(entry.name),
                       'environment': {key: env[key] for key in RUNTIME_ENV if key in env}}
            context['environment']['WINEPREFIX'] = prefix
            context['environment']['WINELOADER'] = runner
            server = Path(runner).with_name('wineserver')
            if server.is_file() and os.access(server, os.X_OK):
                context['environment']['WINESERVER'] = str(server)
            matches.append(context)
        except (OSError, ValueError) as error:
            if paths:
                errors.append(str(error))
    if len(matches) != 1:
        raise ValueError('Need exactly one accessible open launcher; found '+str(len(matches))+'. '+ '; '.join(errors))
    # Container mappings can expose a second, inaccessible spelling of the
    # installation. They must not veto a complete usable context. The Windows
    # helper still verifies the exact launcher identity before termination.
    for error in errors:
        print('Ignored inaccessible launcher candidate: '+error, file=sys.stderr)
    return matches[0]

def main():
    mode, file = sys.argv[1:3]
    if mode == '--detect':
        context = detect()
        Path(file).write_text(json.dumps(context))
        print('Detected installation: '+context['install'])
        print('Detected prefix: '+context['environment']['WINEPREFIX'])
        print('Detected Wine: '+context['runner'])
    elif mode == '--run':
        context = json.loads(Path(file).read_text())
        env = os.environ.copy()
        for key in RUNTIME_ENV + ('WINEPREFIX',):
            env.pop(key, None)
        env.update(context['environment'])
        os.execve(context['runner'], [context['runner'], *sys.argv[3:]], env)
    else:
        raise ValueError('Unknown mode')

if __name__ == '__main__':
    try:
        main()
    except (OSError, ValueError, KeyError) as error:
        sys.exit(str(error))
