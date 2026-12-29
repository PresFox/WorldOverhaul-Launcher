"""Offline MSI database and custom-action tests. Never invokes Install/ExecuteAction.
Usage: python test_installer.py PACKAGE.msi InstallerActions.dll INSTALLER_INPUT_PAYLOAD BUILD_TEST_ROOT [NEWER.msi] [--settings-only]
       python test_installer.py --tables-only PACKAGE.msi INSTALLER_INPUT_PAYLOAD
The input payload includes the pre-staged root WorldOverhaulLoader.dll.
"""
import ctypes as c
from ctypes import wintypes as w
import json
import pathlib
import re
import shutil
import subprocess
import sys
import uuid

settings_only = '--settings-only' in sys.argv
if settings_only: sys.argv.remove('--settings-only')
tables_only = sys.argv[1:2] == ['--tables-only']
if tables_only:
    if settings_only: raise SystemExit('Choose either --tables-only or --settings-only.')
    msi_path, payload = (pathlib.Path(x).resolve() for x in sys.argv[2:])
else:
    msi_path, actions_path, payload, parent = map(lambda x: pathlib.Path(x).resolve(), sys.argv[1:5])
    root = parent / ('installer-validation-' + uuid.uuid4().hex)
    root.mkdir(parents=True)
    game = root / 'Game space unicode ÃƒÂ©'
    game.mkdir()
    exe = game / 'SOVIET64.exe'
    shutil.copy2(payload / 'worldOverhaul.exe', exe)  # Header-only fixture, never launched.
msi = c.WinDLL('msi')
handle = w.UINT
msi.MsiOpenPackageExW.argtypes = [w.LPCWSTR,w.DWORD,c.POINTER(handle)]
msi.MsiSetPropertyW.argtypes = [handle,w.LPCWSTR,w.LPCWSTR]
msi.MsiGetPropertyW.argtypes = [handle,w.LPCWSTR,w.LPWSTR,c.POINTER(w.DWORD)]
msi.MsiDoActionW.argtypes = [handle,w.LPCWSTR]
msi.MsiOpenDatabaseW.argtypes = [w.LPCWSTR,w.LPCWSTR,c.POINTER(handle)]
msi.MsiDatabaseOpenViewW.argtypes = [handle,w.LPCWSTR,c.POINTER(handle)]
msi.MsiViewExecute.argtypes = [handle,handle]
msi.MsiViewFetch.argtypes = [handle,c.POINTER(handle)]
msi.MsiRecordGetStringW.argtypes = [handle,w.UINT,w.LPWSTR,c.POINTER(w.DWORD)]
msi.MsiCloseHandle.argtypes = [handle]
msi.MsiSetInternalUI.argtypes = [w.UINT,c.c_void_p]
msi.MsiSetInternalUI(2,None)  # INSTALLUILEVEL_NONE; suppress error dialog in tests.
if not tables_only:
    actions = c.WinDLL(str(actions_path))
    for name in ('InitializeInstaller','ValidateSelection','ValidateInstallation','ProbeUserIdentity'):
        getattr(actions,name).argtypes=[handle]
        getattr(actions,name).restype=w.UINT
def ok(result):
    assert result == 0, f'MSI error {result}'
def prop(h,name,value): ok(msi.MsiSetPropertyW(h,name,value))
def get(h,name):
    buf=c.create_unicode_buffer(32768); size=w.DWORD(len(buf))
    ok(msi.MsiGetPropertyW(h,name,buf,c.byref(size)))
    return buf.value
def current_user_sid():
    # Read the harness account's SID without the DLL, so the probe below is
    # compared against an independent source.
    out=subprocess.run(['whoami','/user'],capture_output=True).stdout.decode('utf-8','replace')
    match=re.search(r'S-1-[\d-]+',out)
    assert match, 'whoami /user did not report the current SID: '+out
    return match.group(0)
def session():
    h=handle(); ok(msi.MsiOpenPackageExW(str(msi_path),1,c.byref(h)))
    prop(h,'GAMEEXE',str(exe)); ok(actions.InitializeInstaller(h))
    for action in ('CostInitialize','FileCost','CostFinalize'): ok(msi.MsiDoActionW(h,action))
    return h
db=handle(); ok(msi.MsiOpenDatabaseW(str(msi_path),None,c.byref(db)))
def rows(sql):
    view=handle(); ok(msi.MsiDatabaseOpenViewW(db,sql,c.byref(view))); ok(msi.MsiViewExecute(view,0))
    result=[]
    while True:
        row=handle(); code=msi.MsiViewFetch(view,c.byref(row))
        if code==259: break
        ok(code); values=[]
        count=msi.MsiRecordGetFieldCount(row)
        for n in range(1,count+1):
            buf=c.create_unicode_buffer(32768); size=w.DWORD(len(buf))
            ok(msi.MsiRecordGetStringW(row,n,buf,c.byref(size))); values.append(buf.value)
        result.append(values); msi.MsiCloseHandle(row)
    msi.MsiCloseHandle(view); return result
properties=dict(rows('SELECT `Property`, `Value` FROM `Property`'))
clean_release=properties.get('CLEANRELEASE')=='1'
assert properties['UpgradeCode']=='{725BA8DC-E299-43E5-B52C-651064806222}'
artwork_slots=('cover','landscape','hero','logo','icon')
artwork_paths={f'steam-artwork/{slot}.png' for slot in artwork_slots}
installer_files={'worldoverhaul.exe','worldoverhaul_updater.exe','worldoverhaulloader.dll',
                 'launcher-baseline.json','config/launcher/settings.ini','navigation.ini','readme.txt'}
required_include={'worldoverhaul.injector.dll','worldoverhaul.injector.deps.json','worldoverhaul.injector.runtimeconfig.json',
                  'worldoverhaul.buildingeditor.dll','worldoverhaul.nativeviewer.exe','worldoverhaul.corevalidator.exe',
                  'worldoverhaul.definitionvalidator.exe','worldoverhaul.nativesupport.license.txt',
                  'sharpgltf.core.dll','hostfxr.dll','hostpolicy.dll','coreclr.dll',
                  'system.private.corelib.dll','avalonia.dll'}
staged={p.relative_to(payload).as_posix().casefold() for p in payload.rglob('*') if p.is_file()}
settings_path='config/launcher/settings.ini'
staged.add(settings_path)  # Supplied by the builder even when absent from the input.
assets={path for path in staged if path.startswith(('config/launcher/', 'vfx/launcher/', 'tutorials/launcher/'))}
unexpected={path for path in staged-assets if path not in installer_files and not path.startswith('include/')}
assert not unexpected, 'Unexpected files in installer payload: '+repr(sorted(unexpected))
for path in assets:
    assert not path.endswith(('.dll','.exe','.sys','.com','.msi','.ps1','.bat','.cmd','.pdb')), path
    assert not any(part.endswith('.state') for part in path.split('/')), path
required=installer_files | {'include/'+name for name in required_include}
assert required <= staged, 'Missing installer files: '+repr(sorted(required-staged))
baseline=json.loads((payload/'launcher-baseline.json').read_text(encoding='utf-8-sig'))
assert baseline['schemaVersion']==1 and baseline['version']==properties['ProductVersion'], 'Payload marker must match the MSI version'

# Windows Installer records a file's target directory on its component. Resolve
# full paths so similarly named files in different directories stay distinct.
directories={directory:(parent_id,name) for directory,parent_id,name in rows('SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`')}
component_dirs=dict(rows('SELECT `Component`, `Directory_` FROM `Component`'))
files={}
for identifier,component,name,version in rows('SELECT `File`, `Component_`, `FileName`, `Version` FROM `File`'):
    parts=[name.split('|')[-1]]
    directory=component_dirs[component]
    visited=set()
    while directory!='INSTALLFOLDER':
        assert directory in directories and directory not in visited, f'{identifier} is outside INSTALLFOLDER'
        visited.add(directory)
        directory,default_dir=directories[directory]
        # DefaultDir permits target:source and 8.3|long names. A dot means
        # that the directory uses its parent's target.
        leaf=default_dir.split(':')[0].split('|')[-1]
        if leaf!='.':
            parts.append(leaf)
    relative='/'.join(reversed(parts)).casefold()
    assert relative not in files, 'Duplicate MSI target: '+relative
    files[relative]=(identifier,component,version)


def infrastructure_graph(path):
    return pathlib.PurePosixPath(path).name == 'buildinggraph.dll'


assert not any(map(infrastructure_graph, files)), 'Only Infrastructure may install buildingGraph.dll'
expected={path for path in staged if not infrastructure_graph(path)} | artwork_paths
assert files.keys()==expected, f'MSI file paths differ: missing={sorted(expected-files.keys())}, extra={sorted(files.keys()-expected)}'
# Check the actual MSI against the repository, independently of the input and its inventory.
defaults=pathlib.Path(__file__).resolve().parents[1]/'distribution'/settings_path
file_hash=(w.DWORD*5)()  # MSIFILEHASHINFO contains its size and four unsigned words.
file_hash[0]=c.sizeof(file_hash)
msi.MsiGetFileHashW.argtypes=[w.LPCWSTR,w.DWORD,c.POINTER(w.DWORD)]
ok(msi.MsiGetFileHashW(str(defaults),0,file_hash))
settings_id=files[settings_path][0]
stored=rows("SELECT `HashPart1`, `HashPart2`, `HashPart3`, `HashPart4` FROM `MsiFileHash` WHERE `File_` = '"+settings_id+"'")
assert len(stored)==1 and [int(part) & 0xffffffff for part in stored[0]]==file_hash[1:], \
    'MSI launcher settings must match the blank repository defaults'
loader_id,loader_component,loader_version=files['worldoverhaulloader.dll']
attrs,key,directory,condition=rows("SELECT `Attributes`, `KeyPath`, `Directory_`, `Condition` FROM `Component` WHERE `Component` = '"+loader_component+"'")[0]
assert key==loader_id and directory=='INSTALLFOLDER' and not condition, 'The root Loader must be installed as its own file component'
assert not int(attrs) & (16|128) and re.fullmatch(r'\d+(?:\.\d+){1,3}',loader_version), 'The Loader must be a versioned, replaceable, removable MSI file'
assert ['Main'] in rows("SELECT `Feature_` FROM `FeatureComponents` WHERE `Component_` = '"+loader_component+"'"), 'The main installation must include the Loader'
main_components={component for component,feature in rows('SELECT `Component_`, `Feature_` FROM `FeatureComponents`') if feature=='Main'}
policies={component:(int(attrs),key,condition) for component,attrs,key,condition in
          rows('SELECT `Component`, `Attributes`, `KeyPath`, `Condition` FROM `Component`')}
for path in assets:
    identifier,component,_=files[path]
    attrs,key,condition=policies[component]
    assert component in main_components and key==identifier, 'Asset must install with Main at its own key path: '+path
    config=path.startswith('config/launcher/')
    assert bool(attrs & 16)==config and bool(attrs & 128)==(config and not clean_release), 'Incorrect preservation policy: '+path
    migrate=path=='config/launcher/settings.ini' and not clean_release
    assert condition==('NOT LEGACYLAUNCHERSETTINGS' if migrate else ''), 'Incorrect migration condition: '+path
navigation_id,navigation_component,navigation_version=files['navigation.ini']
apphost_id,apphost_component,apphost_version=files['worldoverhaul.exe']
assert navigation_component==apphost_component and navigation_version==apphost_id, 'Navigation must follow the versioned launcher, including edited INIs'
for slot in artwork_slots:
    artwork_id,artwork_component,artwork_version=files[f'steam-artwork/{slot}.png']
    assert not artwork_version and artwork_component!=navigation_component, \
        slot+' artwork is installer-owned data, not part of the versioned launcher component'
assert apphost_version and apphost_version[0].isdigit(), 'Navigation needs a versioned companion parent'
attrs,key,directory=rows("SELECT `Attributes`, `KeyPath`, `Directory_` FROM `Component` WHERE `Component` = '"+navigation_component+"'")[0]
assert key==apphost_id and directory=='INSTALLFOLDER' and not int(attrs) & (16|128)
sequence=dict(rows('SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`'))
assert int(sequence['InstallInitialize']) < int(sequence['RemoveExistingProducts']) < int(sequence['InstallFiles'])
assert int(sequence['ValidateInstallation']) < int(sequence['InstallValidate'])
assert ('CleanWorldOverhaul' in sequence) is clean_release
if clean_release:
    assert properties['REINSTALLMODE']=='amus'
    assert int(sequence['RemoveFiles']) < int(sequence['CleanWorldOverhaul']) < int(sequence['CreateFolders']) < int(sequence['InstallFiles'])
    condition=rows("SELECT `Condition` FROM `InstallExecuteSequence` WHERE `Action` = 'CleanWorldOverhaul'")[0][0]
    assert 'NOT Installed' in condition and 'REMOVE' in condition
    kind=int(rows("SELECT `Type` FROM `CustomAction` WHERE `Action` = 'CleanWorldOverhaul'")[0][0])
    assert kind & 1024 and kind & 2048, 'Cleanup must be deferred and non-impersonated'
    assert not rows("SELECT `Action` FROM `AdminExecuteSequence` WHERE `Action` = 'CleanWorldOverhaul'")
assert not any(a in sequence for a in ('LaunchApplication','LaunchGame'))
assert 'LaunchWorldOverhaul' not in sequence, 'Launch must never run in silent/execute sequence'
launch_events=rows("SELECT `Condition` FROM `ControlEvent` WHERE `Event` = 'DoAction' AND `Argument` = 'LaunchWorldOverhaul'")
assert len(launch_events)==1 and 'NOT Installed' in launch_events[0][0] and 'REMOVE' in launch_events[0][0] and 'HELPERGAME' in launch_events[0][0]

def check_launcher_settings_migration():
    h=session()
    installed=game/'WorldOverhaul'; installed.mkdir(exist_ok=True)
    ok(actions.InitializeInstaller(h))
    assert not get(h,'LEGACYLAUNCHERSETTINGS'), 'Fresh installations must seed launcher defaults'
    for legacy_path in ('injector.ini','config/gui_injector/injector.ini','config/gui_injector/preferences.ini'):
        legacy=installed/legacy_path
        legacy.parent.mkdir(parents=True,exist_ok=True)
        legacy.write_text('# retained legacy user preferences\n')
        ok(actions.InitializeInstaller(h))
        assert get(h,'LEGACYLAUNCHERSETTINGS')=='1', legacy_path+' must prevent default seeding before migration'
        assert not (installed/'config/launcher/settings.ini').exists(), 'Detection must not create settings itself'
        legacy.unlink()
    ok(actions.InitializeInstaller(h))
    assert not get(h,'LEGACYLAUNCHERSETTINGS'), 'Legacy detection must refresh for the selected installation'
    msi.MsiCloseHandle(h)

if settings_only:
    check_launcher_settings_migration()
    msi.MsiCloseHandle(db)
    print('PASS: MSI nested launcher settings, permanent/never-overwrite policy, legacy default-seed suppression, navigation policy and read-only legacy detection. No Install/ExecuteAction invoked.')
    print('Retained isolated fixtures:',root)
    raise SystemExit(0)
# Browse changes session properties inside a custom action; the visible Edit/Text
# controls can only be formatted when a dialog is created, and NewDialog replaces
# the present dialog. The shipped 0.1.7 package published NewDialog for the dialog
# that hosted the publishing control, which the installer rejects with error 2856
# ("Creating a second copy of the dialog") and which left the game field empty.
# A dialog that must render values computed by a custom action therefore has to be
# a different dialog created after that action ran: GameDlg selects, SetupDlg
# reviews the validated result.
new_dialog_events=rows("SELECT `Dialog_`, `Control_`, `Event`, `Argument`, `Condition` FROM `ControlEvent` WHERE `Event` = 'NewDialog'")
assert [row for row in new_dialog_events if row[0]==row[3]]==[], 'a dialog must never publish NewDialog for itself (MSI error 2856)'
dialogs={row[0] for row in rows('SELECT `Dialog`, `Width`, `Height`, `Title`, `Control_First` FROM `Dialog`')}
assert {'GameDlg','SetupDlg'}<=dialogs, 'selection and review must be two distinct dialogs'
assert {'SteamAccountDlg','SteamCloseDlg','SteamCloseRetryDlg','MaintenanceDlg'}<=dialogs, \
    'account choice, the two close pages and the maintenance page must all exist'
# A single resolved path is reviewed directly, so the refresh search page opens
# only for an unresolved or ambiguous selection; an installed product opens the
# maintenance page instead. The Linux helper supplies the selection and uses
# the review page. All three are mutually exclusive and precede the transaction.
ui=rows("SELECT `Action`, `Condition`, `Sequence` FROM `InstallUISequence` ORDER BY `Sequence`")
ui_by_action={row[0]: row for row in ui}
assert ui_by_action['GameDlg'][1]=='NOT Installed AND NOT HELPERGAME AND STEAMDIRECTREVIEW <> 1', ui_by_action['GameDlg']
assert ui_by_action['SetupDlg'][1]=='(NOT Installed AND STEAMDIRECTREVIEW = 1 OR HELPERGAME) AND NOT (REMOVE ~= "ALL")', ui_by_action['SetupDlg']
assert ui_by_action['MaintenanceDlg'][1]=='Installed AND NOT HELPERGAME AND NOT (REMOVE ~= "ALL")', ui_by_action['MaintenanceDlg']
assert int(ui_by_action['GameDlg'][2]) < int(ui_by_action['SetupDlg'][2]) < int(ui_by_action['MaintenanceDlg'][2]) < int(ui_by_action['ExecuteAction'][2]), \
    'the three entry pages are ordered before the transaction'
assert int(ui_by_action['InitializeInstaller'][2]) < int(ui_by_action['DetectSteam'][2]) < int(ui_by_action['ValidateSelection'][2]) < int(ui_by_action['GameDlg'][2]), \
    'Steam candidates are detected, and a resolved path validated, before any page renders'
assert ui_by_action['ValidateSelection'][1]=='GAMEEXE', 'the review page is prevalidated only when a path is already resolved'
assert 'DetectSteam' not in sequence, 'detection is a UI-only action and must never run in the execute sequence'
assert 'ValidateSelection' not in sequence, 'selection validation is a UI-only action'
browse_events=rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'GameDlg' AND `Control_` = 'Browse'")
assert sorted(browse_events,key=lambda row:int(row[3]))==[
    ['DoAction','BrowseGame','1','1'], ['DoAction','ValidateSelection','BROWSESELECTED','2'], ['NewDialog','SetupDlg','BROWSESELECTED','3']], \
    'a canceled or empty file picker must neither validate nor leave the selection page'
# The MSI SQL engine rejects LIKE, so filter the candidate rows in Python.
pick_events=[row for row in rows("SELECT `Control_`, `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'GameDlg' ORDER BY `Control_`, `Ordering`") if row[0].startswith('Pick')]
expected_picks=[]
for index in range(1, 9):
    expected_picks += [['Pick'+str(index),'[STEAMGAMECHOICE]',str(index),'1','1'],
                       ['Pick'+str(index),'DoAction','ApplySteamSelection','1','2'],
                       ['Pick'+str(index),'DoAction','ValidateSelection','1','3'],
                       ['Pick'+str(index),'NewDialog','SetupDlg','1','4']]
assert pick_events==expected_picks, \
    'every detected candidate selects its own index, fills GAMEEXE, validates and then reviews'
assert [row[0] for row in pick_events if row[0].startswith('Pick')][-1]=='Pick8', 'the page lists eight candidates'
next_events=rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'GameDlg' AND `Control_` = 'Next'")
assert sorted(next_events,key=lambda row:int(row[3]))==[['DoAction','ValidateSelection','1','1'], ['NewDialog','SetupDlg','1','2']], \
    'a typed path must be validated before the review page renders it'
controls=rows("SELECT `Dialog_`, `Control`, `Type`, `Property`, `Text` FROM `Control` WHERE `Dialog_` = 'GameDlg'")
game_edits=[row for row in controls if row[2]=='Edit' and row[3]=='GAMEEXE']
assert len(game_edits)==1, 'GAMEEXE stays editable on the selection page only'
expected_game_conditions=[['Browse','Disable','HELPERGAME'], ['Detected','Hide','NOT STEAMGAME1'],
                           ['Game','Disable','HELPERGAME'], ['GameOverflow','Hide','NOT STEAMGAMEOVERFLOW'],
                           ['Hint','Hide','GAMEEXE']]
expected_game_conditions += [['Pick'+str(index),'Hide','NOT STEAMGAME'+str(index)] for index in range(1, 9)]
assert sorted(rows("SELECT `Control_`, `Action`, `Condition` FROM `ControlCondition` WHERE `Dialog_` = 'GameDlg'"))==sorted(expected_game_conditions), \
    "each detected installation offers its own row, an overflow notice covers the rest, a helper binding locks the path and the placeholder hint clears"
hint=[row for row in controls if row[1]=='Hint']
assert hint and hint[0][4]=='Select SOVIET64.exe first', 'the selection page needs the documented placeholder text'
review=rows("SELECT `Dialog_`, `Control`, `Type`, `Property`, `Text` FROM `Control` WHERE `Dialog_` = 'SetupDlg'")
assert [row for row in review if row[1]=='GamePath' and '[GAMEEXE]' in row[4]], 'the review page must display the selected full executable path'
assert [row for row in review if row[1]=='Destination' and '[INSTALLFOLDER]' in row[4]], 'the review page must display the derived destination'
assert [row for row in review if row[1]=='Error' and '[VALIDATIONERROR]' in row[4]], 'the review page must display the validation message'
review_conditions=rows("SELECT `Control_`, `Action`, `Condition` FROM `ControlCondition` WHERE `Dialog_` = 'SetupDlg'")
# Evaluate the compiled MSI conditions, including default visibility. A Show-only
# rule does not hide an initially visible label when its condition is false; it
# previously covered the Steam checkbox despite successful client detection.
msi.MsiEvaluateConditionW.argtypes=[handle,w.LPCWSTR]
msi.MsiEvaluateConditionW.restype=c.c_int
visibility_session=handle()
ok(msi.MsiOpenPackageExW(str(msi_path),1,c.byref(visibility_session)))
steam_attributes={name:int(attrs) for name,attrs in rows("SELECT `Control`, `Attributes` FROM `Control` WHERE `Dialog_` = 'SetupDlg'") if name in ('SteamCheck','SteamInfo','SteamNone')}
for count,available in (('1',True),('',False),('0',False),('2',True),('10',True)):
    prop(visibility_session,'STEAMTARGETCOUNT',count)
    for name,attrs in steam_attributes.items():
        visible=bool(attrs & 2)  # msidbControlAttributesVisible
        effects=[]
        for control,action,condition in review_conditions:
            if control!=name or action not in ('Show','Hide'): continue
            result=msi.MsiEvaluateConditionW(visibility_session,condition)
            assert result in (0,1), ('Invalid visibility condition',condition,result)
            if result==1: effects.append(action=='Show')
        assert len(set(effects))<=1, ('Conflicting Steam visibility actions',name,count,effects)
        if effects: visible=effects[0]
        assert visible==(not available if name=='SteamNone' else available), (name,count,visible)
assert properties['ADDSTEAM']=='1', 'Steam integration remains preselected'
msi.MsiCloseHandle(visibility_session)
assert sorted(row for row in review_conditions if row[0]=='Destination')==[
    ['Destination','Hide','NOT SELECTIONVALID'], ['Destination','Show','SELECTIONVALID']], \
    'an unvalidated selection must not display a derived destination'
assert sorted(row for row in review_conditions if row[0]=='Install')==[
    ['Install','Disable','NOT SELECTIONVALID'], ['Install','Enable','SELECTIONVALID'],
    ['Install','Hide','NOT SELECTIONVALID'], ['Install','Show','SELECTIONVALID']], \
    'Install must be inert until validation succeeds'
assert rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'SetupDlg' AND `Control_` = 'Install' ORDER BY `Ordering`")==[
    ['DoAction','ValidateSelection','1','1'],
    ['NewDialog','SteamAccountDlg','SELECTIONVALID AND ADDSTEAM = 1 AND STEAMNEEDSACCOUNT = 1','2'],
    ['DoAction','PrepareSteamClose','SELECTIONVALID AND ADDSTEAM = 1 AND STEAMNEEDSACCOUNT <> 1','3'],
    ['EndDialog','Return','SELECTIONVALID AND NOT (ADDSTEAM = 1 AND STEAMRUNNING = 1)','4'],
    ['NewDialog','SteamCloseDlg','SELECTIONVALID AND ADDSTEAM = 1 AND STEAMRUNNING = 1','5'],
    ['NewDialog','GameDlg','NOT SELECTIONVALID','6']], \
    'install validates, then asks for an account, closes Steam or returns with the refreshed error'
# A stale candidate index must never overwrite a path the user typed or browsed.
assert 'ApplySteamSelection' not in [row[2] for row in rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'SetupDlg' AND `Control_` = 'Install'")], \
    'the review page must not re-apply a previously clicked candidate over GAMEEXE'
assert rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'SetupDlg' AND `Control_` = 'Back' ORDER BY `Ordering`")==[
    ['NewDialog','GameDlg','1','1']], 'the review page must return to the selection page'
assert rows("SELECT `Text` FROM `Control` WHERE `Dialog_` = 'SetupDlg' AND `Control` = 'Back'")==[['Change...']], \
    'a single resolved path is reviewed directly, so the review page offers an explicit Change affordance'
expected_account_conditions=[['Target'+str(index),'Hide','NOT STEAMTARGETLABEL'+str(index)] for index in range(1, 9)]
expected_account_conditions.append(['TargetOverflow','Hide','NOT STEAMTARGETOVERFLOW'])
assert sorted(rows("SELECT `Control_`, `Action`, `Condition` FROM `ControlCondition` WHERE `Dialog_` = 'SteamAccountDlg'"))==sorted(expected_account_conditions), \
    'only the detected Steam clients/accounts are offered, with an overflow notice for the rest'
assert rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'SteamAccountDlg' AND `Control_` = 'Continue' ORDER BY `Ordering`")==[
    ['DoAction','ApplySteamTarget','1','1'],
    ['DoAction','PrepareSteamClose','ADDSTEAM = 1 AND STEAMNEEDSACCOUNT <> 1','2'],
    ['EndDialog','Return','NOT (ADDSTEAM = 1 AND (STEAMNEEDSACCOUNT = 1 OR STEAMRUNNING = 1))','3'],
    ['NewDialog','SteamCloseDlg','ADDSTEAM = 1 AND STEAMNEEDSACCOUNT <> 1 AND STEAMRUNNING = 1','4']], \
    'the chosen account is applied and Steam is closed before the files are installed'
continue_conditions=[row[2] for row in rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'SteamAccountDlg' AND `Control_` = 'Continue'")]
assert any('STEAMNEEDSACCOUNT = 1' in condition for condition in continue_conditions), \
    'Continue must refuse to leave while the account is still unresolved'
assert rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'SteamAccountDlg' AND `Control_` = 'Back'")==[
    ['NewDialog','SetupDlg','1','1']], 'the account choice returns to the review page'
assert rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'SteamCloseDlg' AND `Control_` = 'Retry' ORDER BY `Ordering`")==[
    ['DoAction','PrepareSteamClose','1','1'], ['EndDialog','Return','NOT (ADDSTEAM = 1 AND STEAMRUNNING = 1)','2'],
    ['NewDialog','SteamCloseRetryDlg','ADDSTEAM = 1 AND STEAMRUNNING = 1','3']], \
    'a failed normal close moves to the retry page instead of recreating the active dialog'
assert rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'SteamCloseRetryDlg' AND `Control_` = 'Retry' ORDER BY `Ordering`")==[
    ['DoAction','PrepareSteamClose','1','1'], ['EndDialog','Return','NOT (ADDSTEAM = 1 AND STEAMRUNNING = 1)','2'],
    ['NewDialog','SteamCloseDlg','ADDSTEAM = 1 AND STEAMRUNNING = 1','3']], \
    'the retry page alternates back to the first close page'
for dialog in ('SteamCloseDlg','SteamCloseRetryDlg'):
    assert rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = '"+dialog+"' AND `Control_` = 'Force' ORDER BY `Ordering`")[0]==[
        'DoAction','ForceCloseSteam','1','1'], 'Steam is only forced closed after an explicit click on '+dialog
    assert rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = '"+dialog+"' AND `Control_` = 'Skip' ORDER BY `Ordering`")==[
        ['[ADDSTEAM]','0','1','1'], ['EndDialog','Return','1','2']], \
        'skipping the Steam shortcut clears the choice and still installs on '+dialog
assert rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'ExitDialog' AND `Control_` = 'Finish' ORDER BY `Ordering`")==[
    ['DoAction','RemoveSteamShortcut','REMOVE ~= "ALL" AND NOT UPGRADINGPRODUCTCODE AND NOT HELPERGAME','1'],
    ['DoAction','RegisterSteamShortcut','ADDSTEAM = 1 AND NOT (REMOVE ~= "ALL") AND NOT HELPERGAME','2'],
    ['DoAction','RestartSteam','STEAMNEEDSRESTART = 1 AND NOT (REMOVE ~= "ALL") AND NOT HELPERGAME','3'],
    ['DoAction','LaunchWorldOverhaul','WIXUI_EXITDIALOGOPTIONALCHECKBOX = 1 AND NOT Installed AND NOT (REMOVE ~= "ALL") AND NOT HELPERGAME AND (STEAMNEEDSRESTART <> 1 OR STEAMREADY = 1)','4'],
    ['EndDialog','Return','1','999']], \
    'the owned shortcut is removed only for a real uninstall, the shortcut is registered, Steam is restarted and verified, and only then may the optional launcher start'
assert 'RegisterSteamShortcut' not in sequence, 'the shortcut is registered after the transaction, never inside it'
# A failed or cancelled uninstall must keep the Steam entry: the removal lives on
# the success exit dialog, and an upgrade's uninstall of the old product is
# excluded so the new install never deletes its own entry.
assert [row for row in rows("SELECT `Dialog_`, `Control_`, `Argument`, `Condition` FROM `ControlEvent` WHERE `Event` = 'DoAction' AND `Argument` = 'RemoveSteamShortcut'")]==[
    ['ExitDialog','Finish','RemoveSteamShortcut','REMOVE ~= "ALL" AND NOT UPGRADINGPRODUCTCODE AND NOT HELPERGAME']], \
    'per-user Steam cleanup runs only from the successful exit dialog, and never during an upgrade uninstall'
for action in ('RemoveSteamShortcut','RemoveSteamShortcutInteractive','RetrySteamIntegration','RestartSteam','RegisterSteamShortcut'):
    assert action not in sequence, action+' must never run inside the installation transaction'
    assert not rows("SELECT `Action` FROM `AdminExecuteSequence` WHERE `Action` = '"+action+"'"), \
        action+' must never run during an administrative extraction'
assert {row[0] for row in rows("SELECT `Action` FROM `CustomAction`")} >= {'RemoveSteamShortcutInteractive','RestartSteam','RetrySteamIntegration'}, \
    'the post-install retry and restart entry points must be exported as custom actions'
assert rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'MaintenanceDlg' AND `Control_` = 'Remove' ORDER BY `Ordering`")==[
    ['[REMOVE]','ALL','1','1'], ['EndDialog','Return','1','2']], \
    'the wizard uninstall asks the installer to remove the product first; the Steam entry is cleared only after that succeeds'
assert rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'MaintenanceDlg' AND `Control_` = 'AddSteam' ORDER BY `Ordering`")==[
    ['DoAction','RetrySteamIntegration','1','1']], 'the maintenance page must offer a real add/retry path'
assert rows("SELECT `Event`, `Argument`, `Condition`, `Ordering` FROM `ControlEvent` WHERE `Dialog_` = 'MaintenanceDlg' AND `Control_` = 'RetryCleanup' ORDER BY `Ordering`")==[
    ['DoAction','RemoveSteamShortcutInteractive','1','1']], 'the maintenance page must offer a cleanup retry'
assert rows("SELECT `Action`, `Condition` FROM `ControlCondition` WHERE `Dialog_` = 'MaintenanceDlg' AND `Control_` = 'RetryCleanup'")==[
    ['Hide','NOT STEAMCLEANUPNEEDED']], 'the cleanup retry is only offered while an owned entry is still recorded'
# Property '0' is a non-empty string, so every Steam gate must compare to 1.
loose=[row for row in rows("SELECT `Dialog_`, `Control_`, `Condition` FROM `ControlEvent`") if row[2] and ('ADDSTEAM' in row[2] or 'STEAMRUNNING' in row[2]) and '= 1' not in row[2]]
assert loose==[], 'every ADDSTEAM/STEAMRUNNING control condition must compare explicitly against 1: '+repr(loose)
secure=properties['SecureCustomProperties'].split(';')
for name in ('ADDSTEAM','STEAMDIRECTREVIEW','STEAMGAMEOVERFLOW','STEAMTARGETOVERFLOW','STEAMTARGETLABEL8',
             'STEAMTARGETROOT8','STEAMTARGETACCOUNT8','STEAMCLOSEDBYINSTALLER','STEAMNEEDSRESTART',
             'STEAMREGISTERED','STEAMREADY','STEAMLAUNCHALLOWED','STEAMCLEANUPNEEDED'):
    assert name in secure, name+' must be a secure custom property for the UI sequence'
for dialog in ('GameDlg','SetupDlg','MaintenanceDlg'):
    assert [row for row in rows("SELECT `Dialog_`, `Control_`, `Event` FROM `ControlEvent` WHERE `Dialog_` = '"+dialog+"' AND `Event` = 'EndDialog'") if row[1]=='Cancel'], \
        dialog+' must keep its Cancel action'
components=dict(rows('SELECT `Component`, `ComponentId` FROM `Component`'))
msi.MsiCloseHandle(db)
if tables_only:
    print('PASS: compiled MSI payload, settings, sequence, wizard and Steam table checks. No custom actions ran.')
    raise SystemExit(0)
if len(sys.argv)>5:
    ok(msi.MsiOpenDatabaseW(str(pathlib.Path(sys.argv[5]).resolve()),None,c.byref(db)))
    newer=dict(rows('SELECT `Property`, `Value` FROM `Property`'))
    assert newer['UpgradeCode']==properties['UpgradeCode']
    assert newer['ProductCode']!=properties['ProductCode']
    assert tuple(map(int,newer['ProductVersion'].split('.')))>tuple(map(int,properties['ProductVersion'].split('.')))
    assert dict(rows('SELECT `Component`, `ComponentId` FROM `Component`'))==components
    msi.MsiCloseHandle(db)
    print('PASS: two versions share upgrade/component identity and have distinct product codes.')
h=session()
assert get(h,'DESKTOPSHORTCUT')=='1' and get(h,'MENUSHORTCUT')=='1'
prop(h,'DESKTOPSHORTCUT',''); prop(h,'MENUSHORTCUT',''); ok(actions.InitializeInstaller(h))
assert not get(h,'DESKTOPSHORTCUT') and not get(h,'MENUSHORTCUT'), 'Initialization must preserve unchecked UI choices'
prop(h,'CHOICESINITIALIZED',''); prop(h,'REGISTEREDGAME',str(exe)); ok(actions.InitializeInstaller(h))
assert not get(h,'DESKTOPSHORTCUT') and not get(h,'MENUSHORTCUT'), 'Upgrade must preserve absent shortcuts'
prop(h,'REGISTEREDGAME','')
prop(h,'BROWSESELECTED','1'); ok(actions.InitializeInstaller(h))
assert not get(h,'BROWSESELECTED'), 'A new session must not inherit a stale file-picker result and navigate by itself'
ok(actions.ValidateSelection(h)); assert get(h,'SELECTIONVALID')=='1',get(h,'VALIDATIONERROR')
assert pathlib.Path(get(h,'INSTALLFOLDER'))==game/'WorldOverhaul'
assert not get(h,'VALIDATIONERROR'), 'A successful validation must clear the previous message'
prop(h,'GAMEEXE',str(game/'missing.exe')); ok(actions.ValidateSelection(h)); assert not get(h,'SELECTIONVALID')
prop(h,'GAMEEXE',str(exe)); prop(h,'REGISTEREDGAME',str(root/'Other'/'SOVIET64.exe'))
ok(actions.ValidateSelection(h)); assert not get(h,'SELECTIONVALID')
prop(h,'REGISTEREDGAME',''); prop(h,'HELPERGAME',str(root/'Other'/'SOVIET64.exe'))
ok(actions.ValidateSelection(h)); assert not get(h,'SELECTIONVALID')
prop(h,'HELPERGAME',''); ok(actions.ValidateInstallation(h))
if clean_release:
    assert get(h,'CleanWorldOverhaul')==str(exe), 'Only the validated game path goes into deferred action data'
    actions.CleanWorldOverhaul.argtypes=[handle]; actions.CleanWorldOverhaul.restype=w.UINT
    assert actions.CleanWorldOverhaul(h)==1603, 'Immediate calls must never delete the folder'
installed=game/'WorldOverhaul'; installed.mkdir(exist_ok=True)
check_launcher_settings_migration()
shutil.copy2(payload/'worldOverhaul.exe',installed/'worldOverhaul.exe')
kernel=c.WinDLL('kernel32',use_last_error=True)
kernel.CreateFileW.argtypes=[w.LPCWSTR,w.DWORD,w.DWORD,c.c_void_p,w.DWORD,w.DWORD,w.HANDLE]
kernel.CreateFileW.restype=w.HANDLE
kernel.CloseHandle.argtypes=[w.HANDLE]
locked=kernel.CreateFileW(str(installed/'worldOverhaul.exe'),0x80000000,0,None,3,0,None)
assert locked not in (None,c.c_void_p(-1).value)
try: assert actions.ValidateInstallation(h)==1603,'Locked payload must block update'
finally: kernel.CloseHandle(locked)
msi.MsiCloseHandle(h)
# The Steam shortcut gate resolves the interactive user with a two-pass
# GetTokenInformation probe: the sizing call reports ERROR_INSUFFICIENT_BUFFER
# and must still count as success. Before that fix the identity was always empty,
# so steam_user_allowed() refused every account with 'Windows could not identify
# the interactive user' and no shortcut was ever written. ProbeUserIdentity is
# read-only, so this exercises the identity path without registering anything.
identity=session()
ok(actions.ProbeUserIdentity(identity))
reported=get(identity,'WORLDOVERHAULUSERSID')
assert re.fullmatch(r'S-1-\d+(-\d+)+',reported), \
    'the probe must report a well-formed user SID, not an empty identity: '+repr(reported)
assert reported==current_user_sid(), \
    'the probe must report the account running setup: '+reported+' != '+current_user_sid()
allowed=get(identity,'WORLDOVERHAULUSERALLOWED')
reason=get(identity,'WORLDOVERHAULUSERREASON')
assert allowed in ('0','1'), 'the probe must report its allow/deny decision: '+repr(allowed)
assert 'could not identify the interactive user' not in reason, reason
if allowed=='0':
    assert any(word in reason for word in ('administrator','SYSTEM','service account')), \
        'a refusal must name a real reason, never a failed identity lookup: '+reason
msi.MsiCloseHandle(identity)
print('PASS: the read-only identity probe resolves the account that runs setup for the Steam shortcut (sid '+reported+', allowed '+allowed+').')
print('PASS: MSI ownership/INI preservation/navigation replacement/sequence; x64 game path; Unicode/spaces; missing game; relocation; helper binding; locked files.')
print('Retained isolated fixtures:',root)
python_code=pathlib.Path(__file__).with_name('linux_installer.py').read_text(encoding='utf-8')
compile(python_code,'linux-installer','exec')
print('PASS: embedded Linux shortcut Python syntax.')
