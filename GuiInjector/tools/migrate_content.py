"""Migrate legacy infrastructure libraries to independent central catalogues.
Copies assets only; old sources remain until the caller archives them after validation.
"""
import json, pathlib, shutil, re, sys
runtime=pathlib.Path(sys.argv[1]).resolve()
vfx=runtime/'vfx/infrastructure';old=vfx/'surfaces';new=vfx/'content'
if new.exists(): raise SystemExit('Destination exists; refusing to overwrite content')
def load(p): return json.loads(p.read_text(encoding='utf-8-sig'))
def write(p,d): p.parent.mkdir(parents=True,exist_ok=True);p.write_text(json.dumps(d,indent=2)+'\n',encoding='utf-8')
def copytree(src,dst):
 shutil.copytree(src,dst,ignore=shutil.ignore_patterns('*.json','*.bak','*.nmf_debug'))
def material(entry,folder): entry['material_definition']=(folder/entry['material']).read_text(encoding='utf-8-sig').splitlines()
specials={x['id']:x for x in load(old/'special_lanes.json')['special_lanes']}
surfaces=load(old/'surfaces.json')
for e in surfaces['surfaces']:
 src=old/e['asset_directory'];material(e,src);copytree(src,new/'surfaces'/e['asset_directory'])
write(new/'surfaces/surfaces.json',surfaces)
lights=load(old/'lights.json')
lights['note']=lights.get('note','').replace('construction points at the catalogue entry that owns the cost of a lighting row.', 'construction_phases owns the cost of a lighting row. material_definition owns the complete material; the MTL file is generated from it.')
for e in lights['lights']:
 src=old/e['asset_directory'];material(e,src)
 e['asset_directory']=str(pathlib.Path(e['asset_directory']).relative_to('lights')).replace('\\','/')
 copytree(src,new/'lights'/e['asset_directory'])
 key=e.pop('construction','special_lanes.json#lights').split('#')[-1]
 e['construction_phases']=specials[key]['construction_phases'];e['render_channel']=specials[key].get('render_channel',4);e['cost_unit']=load(old/'special_lanes.json')['cost_unit']
lights['layout_preview']='lights_preview.png'
shutil.copy2(old/'lights_preview.png',new/'lights/lights_preview.png')
write(new/'lights/lights.json',lights)
props=[]
for path in sorted((old/'props').rglob('prop.json')):
 e=load(path);material(e,path.parent);e['asset_directory']=path.parent.relative_to(old/'props').as_posix()
 copytree(path.parent,new/'props'/e['asset_directory'])
 if e['type'] in specials:
  special=specials[e['type']]
  for key in ['construction_phases','render_channel','lane_token']:e[key]=special[key]
 else:e['construction_phases']=[]
 props.append(e)
lanes=[specials[x] for x in ['tram','trolley']]
for e in lanes:shutil.copy2(old/e['preview'],new/'props'/e['preview'])
write(new/'props/props.json',{'props':props,'lane_types':lanes})
markings=load(old/'markings.json');profile=(runtime/'config/infrastructure/_profiles/line_profiles.ini').read_text(encoding='utf-8-sig')
blocks={m.group(1):m.group(2) for m in re.finditer(r'\$LINE_PROFILE\s+(\S+)\s*\n(.*?)\$LINE_PROFILE_ADD',profile,re.S)}
root=new/'markings';root.mkdir(parents=True,exist_ok=True)
seen=set()
for e in markings['markings']:
 shutil.copy2(old/e['preview'],root/e['preview'])
 if not e.get('token'):
  if e.get('source_texture'):
   src=runtime/e.pop('source_texture');e['texture']=src.name;shutil.copy2(src,root/src.name)
  continue
 key=e['token'].split()[-1];seen.add(key);block=blocks[key]
 fields=dict(re.findall(r'^\$(\w+)\s+([^\r\n]+)',block,re.M))
 e['style']=fields['STYLE'].lower();e['width_m']=float(fields['WIDTH']);e['stripe_length_m']=float(fields.get('STRIPE_LENGTH',3));e['gap_length_m']=float(fields.get('GAP_LENGTH',6));e['texture']=pathlib.Path(fields['TEXTURE']).name
 shutil.copy2(vfx/fields['TEXTURE'],root/e['texture'])
if set(blocks)-seen:raise SystemExit('Uncatalogued profiles require explicit migration: '+str(set(blocks)-seen))
write(root/'markings.json',markings)
print('Migrated',len(surfaces['surfaces']),'surfaces,',len(lights['lights']),'lights,',len(props),'props,',len(markings['markings']),'markings')
