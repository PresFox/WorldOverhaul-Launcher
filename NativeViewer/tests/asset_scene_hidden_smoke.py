"""Hidden native asset transaction regression. No game or desktop interaction."""
import argparse
import copy
import json
import mmap
import struct
import uuid
import time
from pathlib import Path
from api_smoke import Viewer
from road_surface_editor_smoke import mapped_frame, view, SIZE


def photograph(viewer, revision):
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    before = viewer.state()
    with mmap.mmap(-1, 64 + SIZE * SIZE * 4, tagname=name) as shared:
        viewer.command("captureAssetPreview", expected=False, sceneRevision=revision - 1, name=name, size=SIZE)
        assert struct.unpack_from("<q", shared)[0] == 0
        reply = viewer.command("captureAssetPreview", sceneRevision=revision, name=name, size=SIZE)
        image = mapped_frame(shared, reply, SIZE, SIZE)
        assert image.convert("RGB").getextrema() != ((0, 0), (0, 0), (0, 0))
    after = viewer.state()
    assert view(before) == view(after)
    assert before["roadSceneRevision"] == after["roadSceneRevision"]
    return image, reply["captureCamera"]


def check_bridge_preview(viewer, root, output):
    assets = root / 'WorldOverhaul/vfx/infrastructure/content/road_bridges/road_bridge'
    def part(label, model, material, z):
        return dict(id=label, model=str(assets / model), material=str(assets / material),
                    position=dict(x=0, y=8, z=z), shaderProfile='infrastructure')
    spans = [part('deck', 'roadbridge_primary.nmf', 'roadbridge_primary.mtl', 0)]
    for z in (-15, 15):
        spans.append(part('support' + str(z), 'roadbridge_pilier.nmf', 'roadbridge_pilier.mtl', z))
    viewer.command('setCameraMode', mode='center-orbit')
    viewer.command('setTerrainPreset', preset='bridge')
    viewer.command('setSeason', season='grow')
    viewer.command('setTime', hour=12)
    scene = dict(instances=spans, layers=[], primitives=[], billboards=[], preserveView=False)
    revision = viewer.command('replaceAssetScene', **scene)['roadSceneRevision']
    state = viewer.state()
    assert state['terrainPreset'] == 'bridge' and state['water'] == dict(enabled=True, level=0)
    image, canonical = photograph(viewer, revision)
    image.save(output / 'bridge-catalogue.png')
    viewer.command('setCamera', x=40, y=10, z=28, yaw=-1, pitch=-.1)
    moved = viewer.state()['camera']
    assert moved != state['camera']
    _, again = photograph(viewer, revision)
    assert again == canonical and viewer.state()['camera'] == moved
    viewer.command('resetView')
    assert viewer.state()['camera'] == state['camera']
    viewer.command('setTerrainPreset', preset='flat')
    assert not viewer.state()['water']['enabled']


def run(executable, root, output):
    viewer = Viewer(executable, root, '--hidden', '--camera-mode', 'Orbit')
    results = []
    try:
        p = dict(id='point', type='sphere', position=dict(x=0,y=12,z=0),
                 rotation=dict(x=0,y=0,z=0), dimensions=dict(x=.2,y=.2,z=.2),
                 color=dict(r=1,g=.5,b=0,a=1))
        instance = dict(id='lamp', model=str(root/'media_soviet/paths/lampa.nmf'),
                        material=str(root/'media_soviet/paths/lampa.mtl'),
                        position=dict(x=0,y=10,z=0), meshPart=-1,
                        axisScale=dict(x=1,y=1,z=1))
        layer=dict(id='surface',material=str(root/'media_soviet/paths/road_inside.mtl'),shaderProfile='road',
                   vertices=[dict(x=x,y=10.03,z=z,u=u,v=v) for x,z,u,v in [(-2,-2,0,0),(2,-2,1,0),(2,2,1,1),(-2,2,0,1)]],
                   indices=[0,2,1,0,3,2])
        scene = dict(instances=[instance], layers=[layer], primitives=[p], billboards=[], preserveView=False)
        revision=viewer.command('replaceAssetScene', **scene)['roadSceneRevision']
        output.mkdir(parents=True, exist_ok=True)
        image, _ = photograph(viewer, revision)
        image.save(output/'asset-preview.png')
        results.append('native catalogue PNG, stale revision rejected and editor camera restored')
        before=viewer.state()
        assert before['primitiveCount']==1 and before['modelInstances'][0]['id']=='lamp'
        assert before['surfaceLayers']==[dict(id='surface',shaderProfile='road')]
        results.append('model, surface and primitive scene committed')
        viewer.command('setTime', hour=21)
        viewer.command('setSeason', season='winter')
        camera=viewer.state()['camera']
        scene['preserveView']=True
        scene['instances'][0]['axisScale']['y']=1.2
        viewer.command('replaceAssetScene', **scene)
        after=viewer.state()
        assert after['camera']==camera and after['timeOfDay']==21
        assert after['modelInstances'][0]['axisScale']['y'] > 1.19
        results.append('material/geometry edit retained camera and time; nonuniform scale round trip')
        bad=copy.deepcopy(scene)
        bad['primitives']=[]
        bad['instances'][0]['meshPart']=65535
        viewer.command('replaceAssetScene', expected=False, **bad)
        restored=viewer.state()
        assert restored['primitiveCount']==1 and restored['modelInstances']==after['modelInstances']
        assert restored['camera']==camera and restored['surfaceLayers']==after['surfaceLayers']
        results.append('late model-part rejection rolled back primitive and model collections')
        bad=copy.deepcopy(scene);bad['billboards']=[dict(id='point',style='lampGlow',texture='',position=dict(x=0,y=12,z=0),width=1,height=1,color=dict(r=1,g=1,b=1,a=1))]
        viewer.command('replaceAssetScene', expected=False, **bad)
        assert viewer.state()['primitiveCount']==1
        results.append('duplicate cross-collection identity rejected without mutation')
        viewer.command('resize',width=720,height=440)
        assert viewer.state()['modelInstances']==after['modelInstances']
        viewer.command('resetView')
        results.append('resize retained scene and reset remained callable')
        viewer.command('replaceAssetScene',instances=[],layers=[],primitives=[],billboards=[],preserveView=True)
        assert viewer.state()['primitiveCount']==0 and viewer.state()['modelInstances']==[]
        results.append('empty scene clears collections')
        glow=dict(id='glow',style='lampGlow',texture='',position=dict(x=0,y=14,z=0),width=1,height=1,color=dict(r=1,g=.8,b=.5,a=1),strength=2)
        viewer.command('replaceAssetScene',instances=[],layers=[],primitives=[],billboards=[glow],preserveView=True)
        viewer.command('setTime',hour=12);time.sleep(.1)
        assert viewer.state()['billboards'][0]['strength']==0
        viewer.command('setTime',hour=0);time.sleep(.1)
        assert viewer.state()['billboards'][0]['strength']==2
        results.append('native day/night fades original asset lamp strength')
        catalogue=root/'WorldOverhaul/vfx/core/trees/trees.json'
        tree_data=json.loads(catalogue.read_text(encoding='utf-8-sig'))
        species=tree_data['trees'][0]['internal_name']
        tree=[dict(id='preview',type=species,position=dict(x=0,y=10,z=0))]
        viewer.command('refreshTrees',catalogue=str(catalogue),trees=tree,preserveView=False)
        tree_camera=viewer.state()['camera']
        viewer.command('refreshTrees',catalogue=str(catalogue),trees=tree,preserveView=True)
        assert viewer.state()['camera']==tree_camera
        bad_tree=[dict(id='preview',type='nonexistent_type',position=dict(x=0,y=10,z=0))]
        viewer.command('refreshTrees',expected=False,catalogue=str(catalogue),trees=bad_tree,preserveView=False)
        assert viewer.state()['camera']==tree_camera
        viewer.command('renderFrame')
        state=viewer.state()
        assert state['treeCount']==1 and state['billboardCount']==0
        viewer.command('replaceAssetScene',**scene)
        assert viewer.state()['treeCount']==0
        results.append('native Forestry refresh, preservation and invalid type rejection; mixed mode cleanup')
        check_bridge_preview(viewer, root, output)
        results.append('bridge water, assembly-scale reset and square thumbnail independent of the editor camera')
    finally:
        viewer.close()
        output.mkdir(parents=True,exist_ok=True)
        (output/'asset-scene-results.json').write_text(json.dumps(results,indent=2),encoding='utf-8')
        (output/'asset-scene-stderr.log').write_text('\n'.join(viewer.stderr),encoding='utf-8')
    print(json.dumps(results,indent=2))

if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('--viewer',type=Path,required=True);parser.add_argument('--game-root',type=Path,required=True);parser.add_argument('--output',type=Path,required=True)
    a=parser.parse_args();run(a.viewer.resolve(),a.game_root.resolve(),a.output.resolve())
