import importlib.util
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

source = Path(__file__).resolve().parents[3]/'GuiInjector'/'updater-systemd.py'
spec = importlib.util.spec_from_file_location('systemd_bridge', source)
bridge = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bridge)

class SystemdTests(unittest.TestCase):
    def test_service_arguments_and_failure(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            (root/'detect-wine.py').write_text('def detect():\n return '+repr({
                'install': folder, 'runner': '/Proton path/wine64',
                'environment': {'WINEPREFIX': '/prefix with spaces', 'WINEESYNC': '1'}})+'\n')
            request = root/'request.json'
            arguments = ['--package', 'S:\\package with spaces\\$literal', '--parent-pid','304']
            request.write_text(json.dumps(dict(install=folder, updater='S:\\updater.exe',
                                                arguments=arguments, unit='test-unit')))
            with patch.object(bridge.subprocess,'run',return_value=subprocess.CompletedProcess([],0,'accepted','')) as run:
                bridge.main(str(request))
                command = run.call_args.args[0]
                self.assertEqual(command[-len(arguments):], arguments)
                self.assertIn('--property=ExitType=cgroup',command)
                self.assertIn('--expand-environment=no',command)
                self.assertIn('--setenv=WINEPREFIX=/prefix with spaces',command)
                self.assertNotIn('--scope',command)
                self.assertTrue(json.loads(request.with_suffix('.result').read_text())['ok'])
            with patch.object(bridge.subprocess,'run',return_value=subprocess.CompletedProcess([],1,'','No user bus')):
                bridge.main(str(request))
                result = json.loads(request.with_suffix('.result').read_text())
                self.assertFalse(result['ok'])
                self.assertIn('No user bus',result['detail'])

if __name__ == '__main__': unittest.main()
