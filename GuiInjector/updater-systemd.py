import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys

def main(request_file):
    request_path = Path(request_file)
    request = json.loads(request_path.read_text(encoding='utf-8-sig'))
    result_path = request_path.with_suffix('.result')
    try:
        spec = importlib.util.spec_from_file_location('wine_context', request_path.parent/'detect-wine.py')
        detector = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(detector)
        context = detector.detect()
        if not os.path.samefile(context['install'], request['install']):
            raise ValueError('Detected Wine installation does not match the update request.')
        environment = context['environment']
        # The new service needs the desktop session to restart the launcher.
        for key in ('DISPLAY', 'WAYLAND_DISPLAY', 'XAUTHORITY', 'XDG_RUNTIME_DIR', 'DBUS_SESSION_BUS_ADDRESS'):
            if key in os.environ:
                environment[key] = os.environ[key]
        command = ['systemd-run', '--user', '--collect', '--service-type=exec',
                   '--property=ExitType=cgroup',
                   '--expand-environment=no', '--unit='+request['unit'],
                   '--working-directory='+context['install']]
        for key, value in environment.items():
            command.append('--setenv='+key+'='+value)
        command += ['--', context['runner'], request['updater'], *request['arguments']]
        result = subprocess.run(command, capture_output=True, text=True, timeout=30)
        detail = result.stdout + result.stderr
        if result.returncode:
            raise RuntimeError('systemd-run exit '+str(result.returncode)+': '+detail)
        outcome = {'ok': True, 'detail': detail, 'unit': request['unit']}
    except Exception as error:
        outcome = {'ok': False, 'detail': str(error)}
    temporary = result_path.with_suffix('.tmp')
    temporary.write_text(json.dumps(outcome))
    temporary.replace(result_path)

if __name__ == '__main__':
    main(sys.argv[1])
