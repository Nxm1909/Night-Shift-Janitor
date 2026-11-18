"""Blender (headless) preview renderer for the Snatcher clips: lets you look at a pose without opening Unity.

blender -b -P render_preview.py -- <glb> <out_dir> <spec.json>
spec.json: {"scale": 3.6, "eye": 2.44, "points": "points.json", "shots": [{"clip": "WA_Pose_06_Snatch", "time": 0.0, "view": "fp", "dist": 1.2, "name": "x"}]}
  scale / eye : model scale in the game and the player's eye height (metres), so "fp" shows what the player sees
  points      : file written by  node build_anim.js --points  (needed by the "kill" view)
views: "fp"    first person from `dist` metres in front of it, looking at its head (pitch limited like a player's neck)
       "kill"  the kill camera of WeepingAngelController: before the grab the player's eye, after it the eye rides
               between its hands, always looking into its mouth
       "side", "front", "three" (three-quarter): full-body views, `dist` in metres
"""
import bpy, sys, json, math, os
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:]
glb, out_dir, spec_path = argv[0], argv[1], argv[2]
spec = json.load(open(spec_path, encoding="utf-8"))
SCALE, EYE = spec.get("scale", 3.6), spec.get("eye", 2.44)
POINTS = json.load(open(spec["points"], encoding="utf-8")) if spec.get("points") else {}
GRAB, STAND, EYE_UP, EYE_BACK = spec.get("grab", 0.38), spec.get("stand", 1.575), spec.get("eye_up", 0.16), spec.get("eye_back", 0.15)

def point(clip, name, t):
    """Character-space joint position (model units) from the points file -> Blender world (metres)."""
    data = POINTS[clip]
    times = data["times"]
    i = min(range(len(times)), key=lambda k: abs(times[k] - t))
    x, y, z = data[name][i]
    return Vector((x, -z, y - data["ground"])) * SCALE
os.makedirs(out_dir, exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.scene.render.fps = 60  # Set BEFORE import: glTF seconds become Blender frames here.
bpy.ops.import_scene.gltf(filepath=glb)
arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
root = arm
while root.parent: root = root.parent
root.scale = [s * SCALE for s in root.scale]
root.location.z -= next(iter(POINTS.values()))["ground"] * SCALE if POINTS else 0
bpy.context.view_layer.update()

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.render.resolution_x, scene.render.resolution_y = spec.get("res", [640, 360])
scene.render.film_transparent = False
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "TEXTURE"
scene.display.shading.show_shadows = True
scene.display.shading.show_cavity = True
scene.display.shading.show_object_outline = False
world = bpy.data.worlds.new("w"); scene.world = world
world.color = (0.02, 0.02, 0.025)
scene.render.fps = 60

# floor
bpy.ops.mesh.primitive_plane_add(size=40, location=(0, 0, 0))
floor = bpy.context.object
mat = bpy.data.materials.new("floor"); mat.diffuse_color = (0.09, 0.09, 0.1, 1)
floor.data.materials.append(mat)

cam_data = bpy.data.cameras.new("cam"); cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam); scene.camera = cam
cam_data.sensor_fit = "VERTICAL"; cam_data.clip_start = 0.3; cam_data.clip_end = 200

def set_clip(name, t):
    act = bpy.data.actions.get(name)
    if act is None:
        raise SystemExit("no action " + name + " in " + str([a.name for a in bpy.data.actions]))
    ad = arm.animation_data or arm.animation_data_create()
    for tr in list(ad.nla_tracks): tr.mute = True
    ad.action = act
    try:
        if hasattr(ad, "action_slot") and len(act.slots): ad.action_slot = act.slots[0]
    except Exception as e:
        print("slot", e)
    frame = t * scene.render.fps
    scene.frame_set(int(frame), subframe=frame - int(frame))
    bpy.context.view_layer.update()

def head_pos():
    pb = arm.pose.bones.get("mixamorig:Head")
    return arm.matrix_world @ pb.head

def look(cam, pos, target):
    cam.location = pos
    d = Vector(target) - Vector(pos)
    cam.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()

# glTF +Z (facing) -> Blender -Y. The creature faces -Y in Blender; the player stands at y = -dist.
for shot in spec["shots"]:
    set_clip(shot["clip"], shot.get("time", 0.0))
    v, dist = shot.get("view", "fp"), shot.get("dist", 2.0)
    hp = head_pos()
    if v == "kill":
        cam_data.angle = math.radians(60)
        cam_data.clip_start = 0.05  # WeepingAngelEncounter.BeginKill
        t = shot.get("time", 0.0)
        mouth = point(shot["clip"], "Mouth", t)
        if t < GRAB:
            eye = Vector((0, -STAND, EYE))
        else:
            neck = (point(shot["clip"], "LeftHand", t) + point(shot["clip"], "RightHand", t)) / 2
            eye = neck + Vector((0, -EYE_BACK, EYE_UP))
        look(cam, eye, mouth)
    elif v == "fp":
        cam_data.angle = math.radians(60)
        eye = Vector((0, -dist, EYE))
        tgt = Vector(hp)
        d = tgt - eye
        horiz = math.hypot(d.x, d.y)
        pitch = math.degrees(math.atan2(d.z, horiz))
        lim = shot.get("pitch_limit", 30)
        if abs(pitch) > lim:
            tgt = Vector((tgt.x, tgt.y, eye.z + math.tan(math.radians(lim if pitch > 0 else -lim)) * horiz))
        if "pitch" in shot:
            tgt = Vector((0, 0, eye.z + math.tan(math.radians(shot["pitch"])) * dist))
        look(cam, eye, tgt)
    else:
        cam_data.angle = math.radians(40)
        h = 0.5 * 1.02 * SCALE
        r = shot.get("dist", 2.6 * SCALE)
        if v == "side": pos = Vector((r, 0, h))
        elif v == "front": pos = Vector((0, -r, h))
        else: pos = Vector((r * 0.6, -r * 0.8, h * 1.1))
        look(cam, pos, Vector((0, 0, h * 0.95)))
    scene.render.filepath = os.path.join(out_dir, shot["name"] + ".png")
    bpy.ops.render.render(write_still=True)
print("rendered", len(spec["shots"]))
