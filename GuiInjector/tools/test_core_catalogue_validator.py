"""Exercise the offline Core helper against isolated current-format documents."""
from pathlib import Path
import argparse
import subprocess
import tempfile


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--helper', type=Path, required=True)
    parser.add_argument('--config', type=Path, required=True)
    args = parser.parse_args()
    names = ['vehicle_skills.ini', 'construction_phases.ini', 'native_vehicle_skills.ini',
             'native_construction_phases.ini', 'construction_routines.ini']
    originals = {name: (args.config / name).read_text(encoding='utf-8-sig') for name in names}
    passed = 0
    with tempfile.TemporaryDirectory(prefix='wo-core-validator-') as folder:
        root = Path(folder)

        def check(label, changes=None, valid=True, registration='infrastructure'):
            nonlocal passed
            documents = originals | (changes or {})
            for name, text in documents.items():
                (root / name).write_text(text, encoding='utf-8-sig')
            result = subprocess.run([str(args.helper.resolve()), str(root / names[0]),
                                     str(root / names[1]), str(root / 'report.txt'),
                                     str(root / names[2]), str(root / names[3]),
                                     str(root / names[4]), registration], capture_output=True,
                                    text=True, timeout=10, creationflags=subprocess.CREATE_NO_WINDOW)
            assert (result.returncode == 0) == valid, (label, result.returncode, result.stderr)
            assert not list(root.glob('*.state')), 'validator wrote a persistent ledger'
            passed += 1
            print('PASS:', label)
            return (root / 'report.txt').read_text() if valid else result.stderr

        skills, phases = originals[names[0]], originals[names[1]]
        report = check('current installed sources, BOM and component metadata')
        assert '|INTERNAL_PHASE_19|' in report and '|infrastructure' in report
        check('unknown machine', {names[0]: skills.replace('$MACHINE NONE', '$MACHINE BAD')}, False)
        check('unknown work routine', {names[0]: skills.replace('$POSE TUNNEL_FACE', '$POSE BAD')}, False)
        check('duplicate offices', {names[0]: skills.replace('$OFFICE ROAD', '$OFFICE ROAD\n$OFFICE ROAD')}, False)
        check('duplicate dispatch class', {names[0]: skills.replace('$DISPATCH OWN', '$DISPATCH OWN\n$DISPATCH OWN')}, False)
        check('invalid dispatch rate', {names[0]: skills.replace('$DISPATCH OWN', '$DISPATCH OWN SELF -1')}, False)
        check('invalid parameters', {names[0]: skills.replace('$MACHINE NONE', '$PARAMETERS 4\n$MACHINE NONE')}, False)
        check('machine slot upper bound', {names[1]: phases.replace('$MACHINE_SLOTS 1', '$MACHINE_SLOTS 9')}, False)
        check('forbidden custom phase family', {names[1]: phases.replace('$PHASE_LIKE TUNNELING', '$PHASE_LIKE INTERNAL_PHASE_19')}, False)
        check('native identity edit rejected', {names[2]: originals[names[2]].replace('$NAME SKILL_HARVESTING', '$NAME SKILL_CHANGED')}, False)
        check('native nonconstruction field edit rejected', {names[2]: originals[names[2]].replace('$MACHINE NONE', '$MACHINE CRANE', 1)}, False)
        check('native phase rules editable', {names[3]: originals[names[3]].replace('$BUILDING_MACHINE_SLOTS AUTHORED', '$BUILDING_MACHINE_SLOTS 2')})
        check('missing native files use compiled defaults', {names[2]: '', names[3]: ''})
        check('legacy aliases retained', {names[0]: skills.replace('$COPY_SKILL', '$NATIVE_BEHAVIOR'), names[1]: phases.replace('$PHASE_LIKE', '$NATIVE_BEHAVIOR')})
        check('component absent exposes unresolved dependency', registration='none', valid=False)
        check('duplicate identity', {names[0]: skills + skills}, False)
        check('unchanged repeated validation', valid=True)
    print(f'{passed} Core validator cases passed; no runtime state writes.')


if __name__ == '__main__':
    main()
