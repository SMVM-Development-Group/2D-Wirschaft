"""Run in Blender background mode with factory settings."""
import bpy, bmesh
from math import sin, cos, pi, tau, radians
from mathutils import Vector
from pathlib import Path

OUT = Path(__file__).resolve().parent
palette = dict(Keel='39212a', Oak='854225', Chestnut='a9592e', Teak='bf7440',
               Deck='d69050', Honey='edac60', Brass='e69a29', Gold='ffcd54',
               Rope='b5804e', Iron='293341', Steel='556174', Navy='182d57',
               Team='294e91', Linen='fff1cd', Seam='e9cfa2', Red='c52e36',
               Glass='58b5bd', Shadow='191620', Sack='d4b37c')

def obj(name, data, parent):
    o = bpy.data.objects.new(name, data)
    sc.collection.objects.link(o)
    o.parent = parent
    return o

verts, faces, colors = [], [], []
def geo(points, polys, mat):
    start = len(verts)
    verts.extend(points)
    for f in polys:
        faces.append(tuple(start+i for i in f))
        colors.append(mat)

def finish(name, parent=None, closed=True):
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    slots = list(dict.fromkeys(colors))
    for c in slots:
        me.materials.append(mats[c])
    for p,c in zip(me.polygons, colors):
        p.material_index = slots.index(c)
    if closed:
        bm = bmesh.new()
        bm.from_mesh(me)
        bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
        bm.to_mesh(me)
        bm.free()
    verts.clear()
    faces.clear()
    colors.clear()
    return obj(name, me, parent or hull)

def solid(a,b,m):
    n = len(a)
    geo(a+b,[list(reversed(range(n))),list(range(n,2*n))]+
        [(i,(i+1)%n,(i+1)%n+n,i+n) for i in range(n)],m)

def box(x,y,z,w,l,h,m):
    def layer(t):
        return [(x+i*w/2,y+j*l/2,z+t*h/2) for i,j in [(-1,-1),(1,-1),(1,1),(-1,1)]]
    solid(layer(-1),layer(1),m)

def rod(a,b,r,m,end=None,n=8):
    a,b = Vector(a),Vector(b)
    q = (b-a).to_track_quat('Z','Y')
    def ring(v,k):
        return [v+q@Vector((k*cos(i*tau/n),k*sin(i*tau/n),0)) for i in range(n)]
    solid(ring(a,r),ring(b,r if end is None else end),m)

def post(x,y,z,h,r,m,end=None,n=10):
    rod((x,y,z),(x,y,z+h),r,m,end,n)

def barrel(x,y,z):
    for h,r,t in [(0,.21,.25),(.29,.25,.21)]:
        post(x,y,z+h,.29,r,'Chestnut',t,12)
    for h,r in [(.05,.226),(.26,.256),(.48,.228)]:
        post(x,y,z+h,.05,r,'Iron',n=12)
    post(x,y,z+.58,.012,.188,'Teak')
    box(x,y,z+.595,.36,.027,.015,'Oak')

def crate(x,y,z):
    box(x,y,z+.25,.5,.5,.5,'Oak')
    for s in [-1,1]:
        for h in [.04,.46]:
            box(x,y+s*.25,z+h,.51,.04,.06,'Deck')
            box(x+s*.25,y,z+h,.04,.51,.06,'Deck')
        rod((x-.22,y+s*.22,z+.51),(x+.22,y-s*.22,z+.51),.038,'Deck',n=4)
        rod((x-.22,y+s*.26,z+.06),(x+.22,y+s*.26,z+.44),.035,'Teak',n=4)

def coil(x,y,z):
    for j in range(50):
        def p(i):
            r=.08+.0038*i
            return (x+r*cos(.48*i),y+r*sin(.48*i),z+.04)
        rod(p(j),p(j+1),.033,'Rope',n=5)

sides=(-1,1)
def ship():
    # Cross sections from transom to stem
    stations=[(-1,.62),(-.78,.82),(-.5,.95),(-.24,1),(0,1),(.26,.94),
              (.48,.8),(.68,.56),(.86,.29),(1,.035)]
    def edge(i,s,level):
        y,w=stations[i]
        h,k,d=levels[level]
        return (s*w*W*k,y*L*d,h+max(0,y-.48)**2*1.35)
    levels=[(-.78,.11,.84),(-.53,.61,.92),(-.16,.89,.97),(.04,.96,.985),
            (.12,.98,.99),(.36,1,1),(.62,1,1),(.72,1,1)]
    for i in range(9):
        for j,m in enumerate(['Keel','Oak','Chestnut','Brass','Oak','Navy' if big else 'Chestnut','Gold' if big else 'Teak']):
            def section(t):
                return [edge(t,s,l) for s,l in [(-1,j),(1,j),(1,j+1),(-1,j+1)]]
            # Only external faces along the hull
            a,b=section(i),section(i+1)
            fs=[(0,3,7,4),(1,5,6,2)]
            if i==0: fs.append((0,1,2,3))
            if i==8: fs.append((7,6,5,4))
            if j==0: fs.append((0,4,5,1))
            if j==6: fs.append((3,2,6,7))
            geo(a+b,fs,m)
        for s in sides:
            a,b=edge(i,s,-1),edge(i+1,s,-1)
            for h,r,m in [(.03,.078,'Oak'),(.24,.067,'Gold' if big else 'Honey')]:
                rod(Vector(a)+Vector((0,0,h)),Vector(b)+Vector((0,0,h)),r,m)
            for x,y,z in ([a,b] if i==8 else [a]):
                post(x,y,z,.28,.078,'Brass' if big else 'Oak')
                post(x,y,z+.26,.065,.09,'Gold' if big else 'Deck')
        for k in range(14):
            pts=[]
            for t,u in [(i,k),(i,k+1),(i+1,k+1),(i+1,k)]:
                x,y,z=edge(t,1,-1)
                pts.append((x*(u/7-1)*.98,y,z+.006))
            geo(pts,[(0,1,2,3)],['Deck','Teak','Deck','Honey','Teak'][k%5])
    finish('Rumpf und Planken',closed=False)
    rod((0,L*.72,.83),(0,L+1,1.66),.115,'Chestnut',.064)
    for s in sides:
        rod((0,L+1,1.66),(s*.55*W,L*.68,1.02),.023,'Rope')
    post(0,L+1,1.64,.1,.085,'Brass')
    for s in sides:
        for i in [1,2,3,4,5,6]:
            x,y,z=edge(i,s,5)
            rod((x*.97,y,z+.13),(x*1.035,y,z+.13),.089,'Brass')
            rod((x*1.03,y,z+.13),(x*1.044,y,z+.13),.063,'Iron')
    finish('Bugspriet und Bullaugen')
    if size==1:
        for s in sides:
            box(s*.87,-1.38,.88,.09,2.1,.35,'Oak')
            box(0,-1.38+s*1.01,.88,1.75,.09,.35,'Teak')
        for x in [-.54,0,.54]:
            for y in [-.74,-1.32,-1.9]:
                barrel(x,y,.73)
        crate(-.48,1.5,.73)
        crate(.44,-2.87,.73)
        coil(-.42,-2.88,.73)
    else:
        box(0,-.52,.76,1,1,.08,'Shadow')
        for j in range(-5,6):
            for d in [0,1]:
                box(j*.095*d,j*.095*(1-d)-.52,.81,.045 if d else 1,1 if d else .045,.046,'Teak')
        crate(.88,-.54,.73)
        barrel(-.89,-.58,.73)
        barrel(.6,-L*.71,.73)
        coil(-.6,-L*.71,.73)
        if not big:
            crate(-.5,-2.34,.73)
            barrel(.52,-2.38,.73)
            coil(.38,L*.59,.75)
    finish('Ladung')
    if big:
        box(0,-4.72,1.18,2.12,1.42,.96,'Navy')
        for i in range(-2,3):
            x=i*.4
            box(x,-5.44,1.22,.33,.06,.54,'Brass')
            box(x,-5.48,1.22,.26,.04,.45,'Glass')
            box(x,-5.51,1.22,.03,.03,.45,'Navy')
            box(x,-5.51,1.22,.26,.03,.03,'Navy')
        for s in sides:
            for y in [-5.37,-4.08]:
                post(s*1.04,y,.76,1.05,.075,'Gold')
                post(s*1.04,y,1.81,.22,.102,'Honey')
                post(s*1.04,y,2.03,.15,.14,'Brass',.015)
            rod((0,-5.5,1.94),(s*1.18,-5.5,1.68),.055,'Gold')
            def roof(y):
                return [(0,y,1.94),(s*1.18,y,1.68),(s*1.18,y,1.6),(0,y,1.6)]
            solid(roof(-5.49),roof(-3.94),'Team')
            for j in range(4):
                y=-5.46+j*.5
                rod((0,y,1.95),(s*1.18,y,1.69),.033,'Brass')
        box(0,-5.49,.86,2.2,.09,.09,'Gold')
        finish('Heckgalerie')
        for s in sides:
            for y in [-2.46,.06,2.36]:
                box(s*1.28,y,.87,.7,.39,.25,'Oak')
                for t in sides:
                    rod((s*1.26,y+t*.18,.88),(s*1.26,y+t*.25,.88),.14,'Brass')
                finish('Lafette')
                def gun(a,b,r,m,end=None):
                    rod((s*a,y,1.15),(s*b,y,1.15),r,m,end,12)
                gun(.96,1.99,.177,'Iron',.122)
                gun(.88,1,.075,'Brass')
                gun(1,1.06,.185,'Brass')
                gun(1.91,2,.15,'Steel')
                gun(2,2.007,.093,'Shadow')
                guns.append((finish('Kanone'),s))


def cloth(name,wind):
    # Reverse side for single-sided game shaders
    base=len(verts)
    verts.extend([(x,y-.009,z) for x,y,z in verts[:base]])
    faces.extend([tuple(i+base for i in reversed(f)) for f in faces])
    colors.extend(colors[:])
    o=finish(name,closed=False)
    o.shape_key_add(name='Basis')
    key=o.shape_key_add(name='Wind')
    for p in key.data:
        p.co += Vector(wind(*p.co))
    keys.append(key)
    return o

def rig(y,h,w,length):
    z=h-length
    post(0,y,.72,h-.38,.123,'Chestnut',.067,12)
    for t in [.74,.92,h-.14,h+.27]:
        post(0,y,t,.09,.148 if t<1 else .098,'Brass')
    for s in sides:
        rod((0,y+.11,h),(w*s,y+.11,h),.073,'Oak',.052)
        rod((s*w*.94,y+.11,h),(s*w*1.04,y+.11,h),.075,'Brass')
        rod((0,y,h+.31),(w*s,y+.11,h),.019,'Rope')
        for d in [-.66,.35]:
            rod((0,y,h-.05),(s*W*.89,y+d,.89),.022,'Keel')
    finish('Mast und Takelage')
    for s in sides:
        rod((s*w*.91,y+.11,z),(s*W*.92,y-.63,.92),.021,'Rope')
    sheets=finish('Schoten')
    sheets.shape_key_add(name='Basis')
    haul=sheets.shape_key_add(name='Reffen')
    for p in haul.data:
        if p.co.z > (z+.92)/2:
            p.co.z += length*.88
    def point(u,v,offset=0):
        arc=sin(pi*v)
        return (u*w*(1-.09*v+.045*arc),y+.11+length*.31*arc*(1-.37*u*u)+offset,
                h-v*length+.18*v*(1-u*u))
    for j in range(24):
        for i in range(32):
            m='Linen'
            if (size==1 and i in [4,6,25,27]) or (size!=1 and j in ([2,4,21] if size==2 else [2,21])):
                m='Team'
            geo([point(a/16-1,b/24) for a,b in [(i,j),(i+1,j),(i+1,j+1),(i,j+1)]],[(0,1,2,3)],m)
        for i in range(-3,4):
            geo([point(i/4+d,b/24,.006) for d,b in [(-.004,j),(.004,j),(.004,j+1),(-.004,j+1)]],[(0,1,2,3)],'Seam')
    if big:
        def sun(i,r):
            return point(cos(i*pi/16)*r/w,.54+sin(i*pi/16)*r/length,.053)
        for i in range(32):
            for r,t,m in [(0,.215,'Gold'),(.215,.255,'Chestnut'),(.255,.31,'Brass')]:
                pts=[sun(i,r),sun(i,t),sun(i+1,t),sun(i+1,r)]
                geo(pts[:3] if not r else pts,[tuple(range(3 if not r else 4))],m)
            if i%2==0:
                geo([sun(i,.31),sun(i+1,.65 if i%4==0 else .49),sun(i+2,.31)],[(0,1,2)],'Brass' if i%4 else 'Gold')
    sail=cloth('Rahsegel',lambda x,b,c:(0,.20*(b-y-.11)*(1+.12*sin(4*x)),0))
    reef=sail.shape_key_add(name='Reffen',from_mix=False)
    for p in reef.data:
        x,b,c=p.co
        v=(h-c)/length
        p.co.y=y+.11+.19*(b-y-.11)+.064*sin(7*pi*v)
        p.co.z=h-.12*length*v
    # Four positive blend weights form a travelling wave even in FBX.
    waves=[]
    for phase in range(4):
        # Each gust is additive. Mixing in the reef or earlier gusts lifts the sail off its sheets.
        wave=sail.shape_key_add(name='Boe_'+str(phase),from_mix=False)
        for p in wave.data:
            x,b,c=p.co
            u=x/w
            v=(h-c)/length
            angle=5*u-8*v+phase*pi/2
            amp=v*max(0,1-(u/.91)**2)**2
            p.co.y+=.10*amp*sin(angle)
            p.co.z+=.055*amp*v*cos(angle)
        assert all((p.co-b.co).length < .11 for p,b in zip(wave.data,sail.data.shape_keys.reference_key.data))
        waves.append(wave)
    sails.append((reef,haul,waves))

def flag():
    y=L+.98
    post(0,y,1.63,1.27,.045,'Brass')
    post(0,y,2.88,.14,.088,'Gold',.015)
    for i in range(24):
        for j in range(6):
            def p(a,b):
                u=a/24
                return (.41*u+.09*sin(u*9),y-u*1.61,2.82-b*.067-.16*u+.05*sin(9*u))
            if i<19+abs(j-2.5)*2:
                geo([p(i,j),p(i+1,j),p(i+1,j+1),p(i,j+1)],[(0,1,2,3)],'Red' if j else 'Brass')
    cloth('Wimpel',lambda x,b,c:(.24*sin((y-b)*5),0,.085*sin((y-b)*6)))

def animate():
    for label,start,count in clips:
        sc.timeline_markers.new(label,frame=start)
        for i in range(count+1):
            t=i/count
            a=t*tau
            f=start+i
            k=1 if label=='Idle' else 2
            hull.location.z=.061*k*sin(2*a)
            hull.rotation_euler=(.016*k*sin(2*a),.031*k*sin(a),0)
            if label=='Sink':
                hull.location.z=-8*t*t
                hull.rotation_euler=(.5*t,1.15*t,0)
            if label=='Broadside':
                hull.location.z=-.055*sin(pi*t)**2
                hull.rotation_euler=(0,.053*sin(a)*sin(pi*t),0)
            for path in ['location','rotation_euler']:
                hull.keyframe_insert(data_path=path,frame=f)
            q=t*t*(3-2*t)
            folded={'Furl':q,'Unfurl':1-q,'Moored':1}.get(label,0)
            for j,key in enumerate(keys):
                strength=1-folded if j<len(sails) else 1
                key.value=strength*(.5+.46*sin(a*(2*k+j%2)+j))
                key.keyframe_insert(data_path='value',frame=f)
            for j,(reef,haul,waves) in enumerate(sails):
                for key in (reef,haul):
                    key.value=folded
                    key.keyframe_insert(data_path='value',frame=f)
                for phase,key in enumerate(waves):
                    angle=a*(6 if label=='Sail' else 3)+j*1.3-phase*pi/2
                    key.value=(1-folded)*(.32 if label=='Idle' else .86)*max(0,cos(angle))
                    key.keyframe_insert(data_path='value',frame=f)
            for j,(o,s) in enumerate(guns):
                u=max(0,min(1,(i-2-j*1.5)/15))
                o.location.x=-s*.32*min(1,u*7)*(1-u)**2 if label=='Broadside' else 0
                o.keyframe_insert(data_path='location',frame=f)

def camera_and_light():
    cam=obj('Kamera',bpy.data.cameras.new('Kamera'),None)
    sc.camera=cam
    cam.data.type='ORTHO'
    cam.data.ortho_scale=L*2.83
    target=Vector((0,.24,1.72 if not big else 2.03))
    cam.location=target+Vector((13,11,10))
    cam.rotation_euler=(target-cam.location).to_track_quat('-Z','Y').to_euler()
    for area in bpy.context.screen.areas:
        if area.type=='VIEW_3D':
            sp=area.spaces.active
            sp.region_3d.view_rotation=cam.rotation_euler.to_quaternion()
            sp.region_3d.view_location=target
            sp.region_3d.view_distance=L*1.7
            sp.shading.color_type='MATERIAL'
            sp.shading.show_cavity=True
            sp.overlay.show_overlays=False
    for xyz,power in [((-6,4,10),3.3),((5,-6,6),1.6)]:
        light=obj('Sonne',bpy.data.lights.new('Sonne','SUN'),None)
        light.rotation_euler=Vector(xyz).to_track_quat('Z','Y').to_euler()
        light.data.energy=power
        light.data.angle=.22
    sc.world=bpy.data.worlds.new('Himmel')
    sc.world.color=(.46,.56,.68)
    sc.view_settings.view_transform='Khronos PBR Neutral'
    sc.render.engine='CYCLES'
    sc.cycles.samples=18
    sc.cycles.use_denoising=True
    sc.render.resolution_x=720
    sc.render.resolution_y=820
    sc.render.resolution_percentage=100
    sc.render.filepath='//Render/'+name+'_'

for size,name in enumerate(['SmallShip','MediumShip','LargeShip'],1):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version=0
    sc=bpy.context.scene
    sc.render.fps=25
    mats={}
    for c,hexcode in palette.items():
        m=mats[c]=bpy.data.materials.new(c)
        m.diffuse_color=tuple((v/255)**2.2 for v in bytes.fromhex(hexcode))+(1,)
        m.metallic=.52 if c in ['Gold','Brass','Steel','Iron'] else 0
        m.roughness=.38 if m.metallic else .71
        m.use_nodes=True
        bsdf=m.node_tree.nodes.get('Principled BSDF')
        bsdf.inputs['Base Color'].default_value=m.diffuse_color
        bsdf.inputs['Metallic'].default_value=m.metallic
        bsdf.inputs['Roughness'].default_value=m.roughness
        m.use_backface_culling=False
    L,W=[(3.55,1.12),(4.5,1.38),(5.4,1.75)][size-1]
    big=size==3
    keys,guns,sails=[],[],[]
    root=obj(name,None,None)
    hull=obj('Motion',None,root)
    ship()
    for spec in [[(.12,4.52,1.56,2.31)],[(-1.59,5.43,1.93,2.68),(1.44,4.72,1.67,2.33)],
                 [(-3.16,5.47,1.89,2.61),(-.68,6.32,2.22,3.04),(1.95,5.22,1.78,2.46)]][size-1]:
        rig(*spec)
    if big: flag()
    clips=[('Idle',1,100),('Sail',111,100)]+([('Broadside',221,25)] if big else [])+[('Sink',256,20)]
    clips.extend([('Furl',286,50),('Moored',336,100),('Unfurl',436,50)])
    animate()
    sc.frame_end=486
    sc.frame_set(111)
    bpy.ops.export_scene.fbx(filepath=str(OUT/(name+'.fbx')),axis_forward='-Z',axis_up='Y',
        use_mesh_modifiers=False,bake_anim_use_all_actions=False,bake_anim_use_nla_strips=False,
        bake_anim_simplify_factor=0,add_leaf_bones=False)
    camera_and_light()
    sc.use_preview_range=True
    sc.frame_preview_start=111
    sc.frame_preview_end=211
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT/(name+'.blend')),compress=True)
    sc.render.filepath=str(OUT/(name+'.png'))
    box(0,0,-.06,100,100,.1,'Glass')
    finish('Meer',root)
    bpy.ops.render.render(write_still=True)

