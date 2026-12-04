import importlib.util
import os
import json
import shutil
import subprocess
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('detect_wine', Path(__file__).with_name('detect-wine.py'))
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)

class DetectionTests(unittest.TestCase):
    def test_helper_failure_is_visible_and_does_not_start_updater(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            shutil.copyfile(Path(__file__).with_name('run-updater.sh'), root/'run-updater.sh')
            (root/'launcher_identity.exe').touch()
            ready = root/'cache/gui_injector'; ready.mkdir(parents=True)
            (ready/'launcher-update-test.ready').write_text(json.dumps(dict(
                packageRoot='package', installRoot='S:\\WorldOverhaul',
                manifestSha256='abc', branch='stable', version='0.3.8')))
            (root/'detect-wine.py').write_text(
                'import json,sys\nfrom pathlib import Path\n'
                'if sys.argv[1] == "--detect":\n'
                ' Path(sys.argv[2]).write_text(json.dumps({"install":str(Path(__file__).parent)}))\n'
                'else:\n print("simulated Wine failure",file=sys.stderr)\n sys.exit(37)\n')
            result = subprocess.run(['bash', str(root/'run-updater.sh')],
                                    input='\n', text=True, capture_output=True)
            self.assertEqual(result.returncode, 37)
            self.assertIn('Identity helper failed (exit 37)', result.stdout)
            self.assertNotIn('Starting updater for', result.stdout)
            log = next(root.glob('manual-updater-*.log')).read_text()
            self.assertIn('simulated Wine failure', log)
            self.assertIn('The updater has NOT started', log)

    def test_running_context_and_ambiguity(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            proc = root/'proc'; proc.mkdir()
            install = root/'Steam Library'/'WorldOverhaul'; install.mkdir(parents=True)
            (install/'worldOverhaul.exe').touch()
            (install/'worldoverhaul_updater.exe').touch()
            prefix = root/'custom-prefix'; (prefix/'dosdevices').mkdir(parents=True)
            runner = root/'custom-proton'/'wine64'; runner.parent.mkdir()
            runner.write_text('#!/bin/sh\n'); runner.chmod(0o755)
            preloader = runner.with_name('wine64-preloader'); preloader.touch()
            wrapper = root/'protontricks'/'wine'; wrapper.parent.mkdir()
            wrapper.write_text('#!/bin/sh\nexit 1\n'); wrapper.chmod(0o755)
            def process(pid):
                entry = proc/str(pid); entry.mkdir()
                (entry/'exe').symlink_to(preloader)
                (entry/'maps').write_text('1000-2000 r-xp 0 00:00 1 '+str(install/'worldOverhaul.exe')+'\n')
                (entry/'environ').write_bytes(('WINEPREFIX='+str(prefix)+'\0WINELOADER='+str(wrapper)+'\0LD_LIBRARY_PATH=/custom/lib\0SECRET=omit-me\0').encode())
            with self.assertRaises(ValueError): module.detect(proc)
            process(123)
            context = module.detect(proc)
            self.assertEqual(context['runner'], str(runner))
            self.assertEqual(context['environment']['WINELOADER'], str(runner))
            self.assertEqual(context['install'], str(install))
            self.assertEqual(context['environment']['WINEPREFIX'], str(prefix))
            self.assertEqual(context['environment']['LD_LIBRARY_PATH'], '/custom/lib')
            self.assertNotIn('SECRET', context['environment'])
            process(789)
            (proc/'789'/'maps').write_text('1000-2000 r-xp 0 00:00 1 '+str(root/'inaccessible-container'/'worldOverhaul.exe')+'\n')
            # An inaccessible container alias must not veto the valid host path.
            self.assertEqual(module.detect(proc)['linux_pid'], 123)
            process(456)
            with self.assertRaises(ValueError): module.detect(proc)

if __name__ == '__main__': unittest.main()
