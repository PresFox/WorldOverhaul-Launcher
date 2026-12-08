"""Runtime package validation for the schema 5 launcher catalogue."""
import re


def require(condition, message):
    if not condition:
        raise ValueError(message)


def workshop_id(value, allow_unassigned=False):
    if allow_unassigned and value == "":
        return
    require(type(value) is str and re.fullmatch(r"[1-9][0-9]*", value)
            and int(value) < 2**64, "Workshop ID is unassigned or is not a positive uint64 string")


def file_version(value, allow_unassigned=False):
    if allow_unassigned and value == "":
        return
    require(type(value) is str and re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?", value)
            and all(int(part) <= 2147483647 for part in value.split('.')), "Invalid or unassigned DLL version")


def launcher_version(value, allow_unassigned=False):
    file_version(value, allow_unassigned)
    require(value == "" or value.count('.') == 2, "Launcher version must have three numeric parts")


def sha256(value, allow_unassigned=False):
    if allow_unassigned and value == "":
        return
    require(type(value) is str and re.fullmatch(r"[0-9a-f]{64}", value), "Expected a lowercase SHA-256 digest")


def dll_path(value):
    require(type(value) is str and 0 < len(value) <= 240 and value.lower().endswith('.dll'), "Expected a relative DLL path")
    require(not any(c.isspace() or ord(c) < 32 or 127 <= ord(c) <= 159 or c in '<>:"\\|?*' for c in value), "Invalid DLL path")
    for part in value.split('/'):
        require(part not in ('', '.', '..') and not part.endswith(('.', ' '))
                and not re.match(r'^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)', part, re.I), "Invalid DLL path segment")
    path = value.lower()
    if path == 'worldoverhaulloader.dll':
        return
    parts = path.split('/')
    require(len(parts) == 2 and parts[0] in ('bin', 'bin-exp'),
            "Component DLLs belong directly in bin/ or bin-exp/")
    require(parts[1] not in ('worldoverhaulloader.dll', 'worldoverhaul.dll', 'workshopmanager.dll'),
            "Expected a modular component binary")


def component_name(name):
    require(type(name) is str and re.fullmatch(r'[a-z][a-z0-9_]{0,63}', name), "Invalid component name")


def validate_components(components, packages):
    """Track physical packages across channels and binary ownership within each channel."""
    require(type(components) is dict and 'core' in components, "Each branch requires a core component")
    destinations = set()
    for name, component in components.items():
        component_name(name)
        require(type(component) is dict and set(component) - {'published'} == {'workshopId', 'version', 'dlls'},
                "Invalid component fields")
        published = component.get('published', True)
        require(type(published) is bool, "Component published flag must be boolean")
        item_id = component['workshopId']
        workshop_id(item_id, allow_unassigned=not published)
        package_version = component['version']
        require((not published and package_version == '') or
                (type(package_version) is str and len(package_version) <= 64
                 and re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+', package_version)), "Invalid or unassigned package version")
        require(type(component['dlls']) is list and component['dlls'], "Component must list its DLLs")
        files = []
        for dll in component['dlls']:
            require(type(dll) is dict and set(dll) == {'path', 'version', 'sha256'}, "Invalid DLL fields")
            dll_path(dll['path'])
            file_version(dll['version'], allow_unassigned=not published)
            sha256(dll['sha256'], allow_unassigned=not published)
            path = dll['path'].lower()
            destination = path.replace('bin-exp/', 'bin/', 1)
            require(destination not in destinations, "Overlapping DLL ownership within a branch")
            destinations.add(destination)
            files.append((path, dll['version'], dll['sha256']))
        if name == 'core':
            paths = {path for path, _, _ in files}
            require('worldoverhaulloader.dll' in paths and len(paths) > 1,
                    "Core must own the root Loader and a component DLL")
        if item_id:
            identity = (name, published, package_version, sorted(files))
            require(item_id not in packages or packages[item_id] == identity,
                    "Shared Workshop ID must identify the same component, publication state, versions, DLL paths and hashes")
            packages[item_id] = identity


def validate_launcher_package(package, packages):
    require(type(package) is dict and set(package) == {'workshopId', 'version', 'manifestSha256'},
            "Invalid shared launcher package fields")
    item_id, version, digest = package['workshopId'], package['version'], package['manifestSha256']
    if item_id == '' and version == '' and digest == '':
        return
    workshop_id(item_id)
    launcher_version(version)
    sha256(digest)
    require(item_id not in packages, "The launcher Workshop ID cannot also identify a component")


def validate_runtime_packages(branches, launcher_package):
    """Return all assigned runtime IDs, including reserved IDs of unpublished components."""
    require(type(branches) is dict and set(branches) == {'stable', 'beta'}, "Expected stable and beta branches")
    packages = {}
    for entry in branches.values():
        require(type(entry) is dict and set(entry) == {'components'}, "Invalid branch fields")
        validate_components(entry['components'], packages)
    validate_launcher_package(launcher_package, packages)
    ids = set(packages)
    if launcher_package['workshopId']:
        ids.add(launcher_package['workshopId'])
    return ids
