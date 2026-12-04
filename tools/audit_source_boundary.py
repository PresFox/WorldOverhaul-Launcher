"""Enforce launcher-owned compilation inputs, including actual MSVC reads.

Run after a clean build; build directories must be supplied explicitly. Historical
documentation and one-time import provenance are not build inputs. No game or
catalogue assets are read by this audit.
"""
from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import re
import sys

SOURCE_SUFFIXES = {'.c', '.cc', '.cpp', '.cxx', '.h', '.hpp', '.hxx', '.inl', '.cs', '.rc'}
BUILD_SUFFIXES = {'.cmake', '.csproj', '.props', '.targets'}
IGNORE_DIRS = {'.git', 'bin', 'obj', 'artifacts', 'build', '__pycache__', '.vs', 'test-work'}
FOREIGN_SOURCE = re.compile(r'(?:src_experimental|[/\\]WorldOverhaul[/\\]src[/\\]|(?:\.\.[/\\])+src[/\\])', re.I)
QUOTED_INCLUDE = re.compile(r'^\s*#\s*include\s*"([^"]+)"', re.M)


def inside(path: Path, root: Path) -> bool:
    try:
        path.resolve().relative_to(root.resolve())
        return True
    except ValueError:
        return False


def source_files(root: Path):
    for current, dirs, files in os.walk(root, followlinks=False):
        dirs[:] = sorted(d for d in dirs if d not in IGNORE_DIRS)
        for name in sorted(files):
            path = Path(current) / name
            if path.suffix.lower() in SOURCE_SUFFIXES | BUILD_SUFFIXES or name == 'CMakeLists.txt':
                yield path


def audit_sources(root: Path) -> tuple[int, list[str]]:
    errors = []
    count = 0
    for path in source_files(root):
        count += 1
        if not inside(path, root):
            errors.append(f'Source link escapes checkout: {path}')
            continue
        text = path.read_text(encoding='utf-8-sig', errors='replace')
        for include in QUOTED_INCLUDE.finditer(text):
            value = include.group(1)
            if FOREIGN_SOURCE.search(value):
                errors.append(f'Foreign source include: {path}: {value}')
            candidate = path.parent / value
            if candidate.exists() and not inside(candidate, root):
                errors.append(f'Include escapes checkout: {path}: {value}')
            if Path(value).suffix.lower() in {'.cpp', '.cc', '.cxx'}:
                errors.append(f'Implementation included instead of compiled: {path}: {value}')
        if path.suffix.lower() in BUILD_SUFFIXES or path.name == 'CMakeLists.txt':
            # Ignore descriptive comments, not commands that smuggle in a path.
            for number, line in enumerate(text.splitlines(), 1):
                if not line.lstrip().startswith(('#', '<!--')) and FOREIGN_SOURCE.search(line):
                    errors.append(f'Foreign build input: {path}:{number}: {line.strip()}')
    return count, errors


def read_tracking_paths(path: Path):
    raw = path.read_bytes()
    encoding = 'utf-16' if raw.startswith((b'\xff\xfe', b'\xfe\xff')) else 'utf-8-sig'
    for line in raw.decode(encoding, errors='replace').splitlines():
        # MSBuild caret records can contain several source paths separated by '|'.
        for value in line.lstrip('^').split('|'):
            value = value.strip()
            if value and (Path(value).is_absolute() or re.match(r'^[A-Za-z]:[/\\]', value)):
                yield Path(value)


def audit_reads(builds: list[Path], allowed: list[Path]) -> tuple[dict, list[str]]:
    logs = []
    paths = set()
    for build in builds:
        logs.extend(sorted(build.rglob('CL.read.*.tlog')))
        logs.extend(sorted(build.rglob('RC.read.*.tlog')))
    for log in logs:
        paths.update(read_tracking_paths(log))
    errors = []
    if builds and not logs:
        errors.append('No compiler dependency records found: clean MSVC build evidence is required.')
    source_reads = sorted((p for p in paths if p.suffix.lower() in SOURCE_SUFFIXES), key=str)
    for path in source_reads:
        if FOREIGN_SOURCE.search(str(path)) or not any(inside(path, root) for root in allowed):
            errors.append(f'Unapproved compiler input: {path}')
    return {'trackingLogs': len(logs), 'uniqueReads': len(paths),
            'sourceReads': len(source_reads), 'sourcePaths': [str(p) for p in source_reads]}, errors


def audit_managed_items(exports: list[Path], allowed: list[Path]) -> tuple[int, list[str]]:
    """Read evaluated MSBuild -getItem:Compile,ProjectReference output."""
    count, errors = 0, []
    for export in exports:
        items = json.loads(export.read_text(encoding='utf-8-sig'))['Items']
        for name in ('Compile', 'ProjectReference', 'EmbeddedResource', 'AvaloniaResource'):
            for item in items.get(name, []):
                path = Path(item['FullPath'])
                count += 1
                if FOREIGN_SOURCE.search(str(path)) or not any(inside(path, root) for root in allowed):
                    errors.append(f'Unapproved managed {name}: {path}')
    return count, errors


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument('--build', type=Path, action='append', default=[])
    parser.add_argument('--allow', type=Path, action='append', default=[],
                        help='Explicit toolchain or pinned package root; never a foreign project source tree')
    parser.add_argument('--report', type=Path)
    parser.add_argument('--msbuild-items', type=Path, action='append', default=[])
    args = parser.parse_args()
    source = args.source.resolve(strict=True)
    allowed = [source, *[p.resolve(strict=True) for p in args.build],
               *[p.resolve(strict=True) for p in args.allow]]
    # Do not accidentally authorize a drive root or a directory enclosing the
    # checkout. Builds and dependencies belong in narrow, independently named roots.
    for path in allowed[1:]:
        if path == Path(path.anchor) or (inside(source, path) and path != source):
            parser.error(f'Allowed input root is too broad: {path}')
    count, errors = audit_sources(source)
    evidence, read_errors = audit_reads(args.build, allowed)
    errors.extend(read_errors)
    managed_count, managed_errors = audit_managed_items(args.msbuild_items, allowed)
    errors.extend(managed_errors)
    report = {'source': str(source), 'sourceFilesAudited': count,
              'allowedRoots': [str(p) for p in allowed], **evidence,
              'managedItems': managed_count, 'errors': errors, 'passed': not errors}
    if args.report:
        args.report.parent.mkdir(parents=True, exist_ok=True)
        args.report.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print(f"{'FAIL' if errors else 'PASS'}: {count} source/build files, "
          f"{evidence['trackingLogs']} dependency logs, {evidence['sourceReads']} source reads")
    for error in errors:
        print(error, file=sys.stderr)
    return 1 if errors else 0


if __name__ == '__main__':
    raise SystemExit(main())
