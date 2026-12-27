import bpy
from pathlib import Path
src=Path('Temp/IslesPack').resolve()
out=Path('Assets/Resources/Isles3D').resolve()
tex=out/'Maps'
tex.mkdir(exist_ok=True)
def export(name,objs,nla=False):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.hide_set(False)
        o.hide_select=False
        o.select_set(True)
    bpy.ops.export_scene.fbx(filepath=str(out/(name+'.fbx')),use_selection=True,
        object_types={'ARMATURE','MESH','EMPTY'},add_leaf_bones=False,
        bake_anim_use_nla_strips=nla,bake_anim_use_all_actions=False,
        bake_anim_step=3,bake_anim_simplify_factor=.5,path_mode='STRIP')
def maps():
    for im in bpy.data.images:
        if im.name.endswith(('_Albedo','_Normal','_Roughness')) or im.name[:2] in ('01','02','03','04'):
            p=tex/(im.name+'.png')
            if not p.exists(): im.save(filepath=str(p))
for path in sorted((src/'Szenen').glob('*.blend')):
    bpy.ops.wm.open_mainfile(filepath=str(path))
    maps()
    for s in bpy.data.scenes:
        bpy.context.window.scene=s
        build=s.name.startswith('Aufbau')
        if build: s.frame_set(100)
        objects=[o for o in s.objects if o.type in ('MESH','EMPTY','ARMATURE') and o.name!='Szene - Boden']
        rig=next((o for o in objects if o.type=='ARMATURE'),None)
        crew=[o for o in objects if rig and (o==rig or o in rig.children_recursive or o.name.startswith('Splitter'))]
        export(path.stem, [o for o in objects if o not in crew]) if build or len(bpy.data.scenes)==1 else None
        if crew: export('Job_'+path.stem,crew)
bpy.ops.wm.open_mainfile(filepath=str(src/'Figuren/Crew-Textured.blend'))
maps()
for rig in [o for o in bpy.context.scene.objects if o.type=='ARMATURE']:
    ad=rig.animation_data_create()
    actions=[a for a in bpy.data.actions if a.name.startswith(rig.name+'_')]
    ad.action=None
    for a in actions:
        tr=ad.nla_tracks.new()
        st=tr.strips.new(a.name,1,a)
        st.name=a.name
        tr.mute=True
    export(rig.name,[o for o in bpy.context.scene.objects if o==rig or o in rig.children_recursive],True)
