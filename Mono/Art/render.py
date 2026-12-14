"""Render the app mark with Blender in background mode."""
import bpy
import math
from mathutils import Vector, Matrix, Euler
from pathlib import Path
from math import radians as rad

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = 'CYCLES'
prefs = bpy.context.preferences.addons['cycles'].preferences
try:
    prefs.compute_device_type = 'OPTIX'
    prefs.get_devices()
    if any(d.type == 'OPTIX' for d in prefs.devices):
        for d in prefs.devices:
            d.use = d.type == 'OPTIX'
        scene.cycles.device = 'GPU'
except TypeError:
    pass
scene.cycles.samples = 48
scene.cycles.use_denoising = True
scene.cycles.max_bounces = 9
scene.render.film_transparent = True
scene.render.resolution_percentage = 100
scene.render.resolution_x = 1200
scene.render.resolution_y = 1080
scene.render.image_settings.file_format = 'PNG'
scene.render.image_settings.color_mode = 'RGBA'
scene.world = bpy.data.worlds.new('Studio')
scene.world.color = (.036,)*3
scene.view_settings.view_transform = 'AgX'
scene.view_settings.look = 'AgX - Medium High Contrast'

def surface(name, base, metal, rough, coat=0, emit=0):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    inputs = mat.node_tree.nodes['Principled BSDF'].inputs
    inputs['Base Color'].default_value = (base, base, base, 1)
    inputs['Metallic'].default_value = metal
    inputs['Roughness'].default_value = rough
    inputs['Coat Weight'].default_value = coat
    inputs['Coat Roughness'].default_value = .085
    inputs['Emission Color'].default_value = (1,1,1,1)
    inputs['Emission Strength'].default_value = emit
    return mat

ink = surface('Black enamel', .010, .31, .27, .47)
rim = surface('Graphite', .16, .91, .17, .64)
glass = surface('Glass', .50, .13, .105, .4)
glass.node_tree.nodes['Principled BSDF'].inputs['Transmission Weight'].default_value = .93
pearl = surface('Porcelain', .86, .12, .27, .45, .12)
metal = surface('Polished edge', .78, .995, .135, .5)
silver = surface('Satin', .54, .78, .27, .21)

def pose(x,y,a):
    return Euler(tuple(map(rad,(x,y,a))), 'ZXY').to_matrix().to_4x4()

view = pose(-27,-31,-16)
def prism(label, pts, depth, z, bevel, mat, spin=0):
    points = [(x,y,e*depth/2) for e in (-1,1) for x,y in pts]
    n = len(pts)
    faces = [tuple(reversed(range(n))),tuple(range(n,2*n))]
    for i in range(n):
        j=(i+1)%n
        faces.append((i,j,j+n,i+n))
    mesh=bpy.data.meshes.new(label)
    mesh.from_pydata(points,[],faces)
    mesh.update()
    obj=bpy.data.objects.new(label,mesh)
    scene.collection.objects.link(obj)
    obj.matrix_world = view @ Matrix.Translation((0,0,z)) @ Matrix.Rotation(rad(spin),4,'Z')
    mesh.materials.append(mat)
    for poly in mesh.polygons:
        poly.use_smooth=True
    mod=obj.modifiers.new('Machined edges','BEVEL')
    mod.width=bevel
    mod.segments=10
    mod.use_clamp_overlap=False
    mod.harden_normals=True
    mod=obj.modifiers.new('Planar shading','WEIGHTED_NORMAL')
    mod.keep_sharp=True

def tile(name,size,depth,z,bevel,mat,spin=0):
    radius = size*.245
    edge=size*.5-radius
    pts=[]
    for i,(sx,sy) in enumerate([(1,1),(-1,1),(-1,-1),(1,-1)]):
        for j in range(33):
            a=math.pi*.5*(i+j/32)
            pts.append((sx*edge+math.cos(a)*radius,sy*edge+math.sin(a)*radius))
    prism(name,pts,depth,z,bevel,mat,spin)

tile('Shadow',2.37,.21,-.56,.088,rim,-4)
tile('Crystal',2.41,.14,-.466,.059,glass,-4)
tile('Mirror',2.42,.05,-.384,.021,metal,-4)
tile('Ceramic',2.42,.252,-.066,.094,pearl,-2)
tile('Titanium',2.386,.059,.041,.028,silver,-2)
tile('Foundation',2.41,.215,.404,.082,rim)
tile('Chamfer',2.397,.08,.475,.036,metal)
tile('Screen',2.37,.165,.534,.076,ink)

def glyph(name,pts):
    # Round the silhouette before giving the inlay a second, shallower bevel.
    rounded=[]
    for i,pt in enumerate(pts):
        p=Vector(pt)
        a=Vector(pts[i-1])-p
        b=Vector(pts[(i+1)%len(pts)])-p
        d=min(.096,.47*a.length,.47*b.length)
        for j in range(9):
            t=j/8
            rounded.append(tuple(p+d*((1-t)**2*a.normalized()+t*t*b.normalized())))
    area=sum(p[0]*q[1]-p[1]*q[0] for p,q in zip(rounded,rounded[1:]+rounded[:1]))
    prism(name,rounded if area>0 else rounded[::-1],.109,.664,.029,pearl)

glyph('Download',[(-.123,.738),(.123,.738),(.123,.036),(.395,.308),(.567,.136),
                  (0,-.431),(-.567,.136),(-.395,.308),(-.123,.036)])
glyph('Tray',[(-.725,-.327),(-.511,-.327),(-.511,-.552),(.511,-.552),(.511,-.327),
              (.725,-.327),(.725,-.759),(-.725,-.759)])

def softbox(name,where,w,h,energy,roll=0,target=(0,0,0)):
    lamp=bpy.data.lights.new(name,'AREA')
    lamp.shape='RECTANGLE'
    lamp.size=w
    lamp.size_y=h
    lamp.energy=energy
    obj=bpy.data.objects.new(name,lamp)
    scene.collection.objects.link(obj)
    obj.location=where
    obj.rotation_euler=((Vector(target)-Vector(where)).to_track_quat('-Z','Y').to_matrix() @ Matrix.Rotation(rad(roll),3,'Z')).to_euler()

softbox('Silk',(-3.7,4.4,5.5),4.6,3.9,560,22)
softbox('Bar',(-4.6,1.5,1.8),.24,5.9,265,-29)
softbox('Top edge',(0,4.6,-1),6,.47,600,16)
softbox('Bottom strip',(-1,-4.9,1.2),5.7,.44,370,19)
softbox('Edge',(4.8,-.7,2.3),1.8,5.1,630,-35)
softbox('Bounce',(1,0,-4),4,3.8,380,22)
softbox('Glint',(-4.9,3.5,-1),2.8,.76,185,-19)
bpy.ops.object.camera_add(location=(0,0,9))
camera=bpy.context.object
camera.data.type='ORTHO'
camera.data.ortho_scale=3.84
scene.camera=camera
scene.render.filepath=str(Path(__file__).with_name('stack.png'))
bpy.ops.render.render(write_still=True)
