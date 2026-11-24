"""Writes the Unity .anim clips of the Snatcher from snatcher_weeping_angel_anim.json.

The game uses the FBX import of the rig (Assets/_Project/Models/Snatcher/Snatcher_WeepingAngel.fbx) with one .anim
file per clip next to it; the AnimatorController refers to those files by GUID. This script rewrites the .anim files
in place (their .meta files, and so their GUIDs, are untouched), so nothing has to be re-wired in Unity.

Conversion glTF -> this FBX rig (checked against the clips that were exported through Blender):
  rotation  (x, y, z, w)  ->  (x, -y, -z, w)            position (x, y, z) -> (-x, y, z) * 0.01
  Hips only: the Armature node (+90 deg about X, scale 0.01) is folded into the Hips, so its rotation is
             Armature * Hips and its position is rotated by the Armature first.
Every frame is a key with smooth (central difference) tangents; a looping clip wraps its tangents around.

Usage:  python json_to_unity_anim.py [--json ../snatcher_weeping_angel_anim.json] [--out <folder>] [--only CLIP ...]
"""
import argparse
import json
import math
from pathlib import Path

HERE = Path(__file__).resolve().parent
DEFAULT_JSON = HERE.parent / "snatcher_weeping_angel_anim.json"
DEFAULT_OUT = HERE.parents[5] / "_Project" / "Models" / "Snatcher"      # Assets/_Project/Models/Snatcher
RIG_REST = HERE / "unity_rig_rest.json"                                  # paths + rest pose of the FBX rig in Unity
S = math.sin(math.pi / 4)
ARMATURE = (S, 0.0, 0.0, S)


def qmul(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return (aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz)


def qrot(q, v):
    x, y, z = v
    p = qmul(qmul(q, (x, y, z, 0.0)), (-q[0], -q[1], -q[2], q[3]))
    return p[0], p[1], p[2]


def fmt(v):
    if v == 0:
        return "0"
    return repr(round(float(v), 9)) if abs(v) >= 1e-4 else f"{v:.9g}"


def vec(names, values):
    return "{" + ", ".join(f"{n}: {fmt(v)}" for n, v in zip(names, values)) + "}"


def slopes(times, values, loop):
    """Central-difference tangents per component; one-sided at the ends, wrapped for a loop."""
    n, dim = len(values), len(values[0])
    out = []
    for i in range(n):
        if n == 1:
            out.append([0.0] * dim)
            continue
        if loop and i in (0, n - 1):          # first and last key hold the same pose
            a, b, dt = values[n - 2], values[1], (times[n - 1] - times[n - 2]) + (times[1] - times[0])
        elif i == 0:
            a, b, dt = values[0], values[1], times[1] - times[0]
        elif i == n - 1:
            a, b, dt = values[n - 2], values[n - 1], times[n - 1] - times[n - 2]
        else:
            a, b, dt = values[i - 1], values[i + 1], times[i + 1] - times[i - 1]
        out.append([(y - x) / dt if dt > 0 else 0.0 for x, y in zip(a, b)])
    return out


def curve_block(path, times, values, names, loop, rotation_order=True):
    sl = slopes(times, values, loop)
    third = vec(names, [0.33333334] * len(names))
    lines = ["  - curve:", "      serializedVersion: 2", "      m_Curve:"]
    for t, v, s in zip(times, values, sl):
        lines += ["      - serializedVersion: 3", f"        time: {fmt(t)}", f"        value: {vec(names, v)}",
                  f"        inSlope: {vec(names, s)}", f"        outSlope: {vec(names, s)}", "        tangentMode: 0",
                  "        weightedMode: 0", f"        inWeight: {third}", f"        outWeight: {third}"]
    lines += ["      m_PreInfinity: 2", "      m_PostInfinity: 2"]
    if rotation_order:
        lines.append("      m_RotationOrder: 4")
    lines.append(f"    path: {path}")
    return "\n".join(lines)


def continuous(quats):
    out = [quats[0]]
    for q in quats[1:]:
        p = out[-1]
        out.append(q if sum(a * b for a, b in zip(p, q)) >= 0 else tuple(-c for c in q))
    return out


def build_clip(clip, rig, fps):
    times = clip["times"]
    end = [times[0], times[-1]]
    loop = bool(clip["loop"])
    tracks = {b["bone"]: b for b in clip["bones"]}
    rot_blocks, pos_blocks, scale_blocks = [], [], []
    for joint in rig["paths"]:
        path, bone = joint["path"], joint["path"].split("/")[-1]
        tr = tracks.get(bone)
        if tr:
            n = len(times)
            quats = [tuple(tr["rot"][4 * i:4 * i + 4]) for i in range(n)]
            if bone.endswith("Hips"):
                quats = [qmul(ARMATURE, q) for q in quats]
            quats = continuous([(q[0], -q[1], -q[2], q[3]) for q in quats])
            rot_blocks.append(curve_block(path, times, quats, "xyzw", loop))
        else:
            rot_blocks.append(curve_block(path, end, [joint["rot"]] * 2, "xyzw", loop))
        if tr and tr.get("pos"):
            pos = [tuple(tr["pos"][3 * i:3 * i + 3]) for i in range(len(times))]
            if bone.endswith("Hips"):
                pos = [qrot(ARMATURE, p) for p in pos]
            pos = [(-p[0] * 0.01, p[1] * 0.01, p[2] * 0.01) for p in pos]
            pos_blocks.append(curve_block(path, times, pos, "xyz", loop))
        else:
            pos_blocks.append(curve_block(path, end, [joint["pos"]] * 2, "xyz", loop))
        scale_blocks.append(curve_block(path, end, [joint["scale"]] * 2, "xyz", loop))
    return f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!74 &7400000
AnimationClip:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: {clip["name"]}
  serializedVersion: 7
  m_Legacy: 0
  m_Compressed: 0
  m_UseHighQualityCurve: 1
  m_RotationCurves:
{chr(10).join(rot_blocks)}
  m_CompressedRotationCurves: []
  m_EulerCurves: []
  m_PositionCurves:
{chr(10).join(pos_blocks)}
  m_ScaleCurves:
{chr(10).join(scale_blocks)}
  m_FloatCurves: []
  m_PPtrCurves: []
  m_SampleRate: {fps}
  m_WrapMode: 0
  m_Bounds:
    m_Center: {{x: 0, y: 0, z: 0}}
    m_Extent: {{x: 0, y: 0, z: 0}}
  m_ClipBindingConstant:
    genericBindings: []
    pptrCurveMapping: []
  m_AnimationClipSettings:
    serializedVersion: 2
    m_AdditiveReferencePoseClip: {{fileID: 0}}
    m_AdditiveReferencePoseTime: 0
    m_StartTime: 0
    m_StopTime: {fmt(times[-1])}
    m_OrientationOffsetY: 0
    m_Level: 0
    m_CycleOffset: 0
    m_HasAdditiveReferencePose: 0
    m_LoopTime: {1 if loop else 0}
    m_LoopBlend: 0
    m_LoopBlendOrientation: 0
    m_LoopBlendPositionY: 0
    m_LoopBlendPositionXZ: 0
    m_KeepOriginalOrientation: 0
    m_KeepOriginalPositionY: 1
    m_KeepOriginalPositionXZ: 0
    m_HeightFromFeet: 0
    m_Mirror: 0
  m_EditorCurves: []
  m_EulerEditorCurves: []
  m_HasGenericRootTransform: 0
  m_HasMotionFloatCurves: 0
  m_Events: []
"""


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--json", type=Path, default=DEFAULT_JSON)
    ap.add_argument("--out", type=Path, default=DEFAULT_OUT)
    ap.add_argument("--only", nargs="*", help="clip names to write (default: all)")
    args = ap.parse_args()
    data = json.loads(args.json.read_text(encoding="utf-8"))
    rig = json.loads(RIG_REST.read_text(encoding="utf-8"))
    args.out.mkdir(parents=True, exist_ok=True)
    for clip in data["clips"]:
        if args.only and clip["name"] not in args.only:
            continue
        text = build_clip(clip, rig, data["fps"])
        target = args.out / f"{clip['name']}.anim"
        target.write_text(text, encoding="utf-8", newline="\n")
        print(f"wrote {target.name}: {len(clip['times'])} keys, {clip['duration']} s, {len(text) / 1e6:.2f} MB")


if __name__ == "__main__":
    main()
