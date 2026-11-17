// Authoring helper: finds arm deltas that put a wrist where you want it in a pose (no IK at runtime; paste the result
// into the pose in snatcher_anim.js).
//   node solve_arm.js <Pose> <Left|Right> <x> <y> <z> [elbowOut=0.5]
// Target in character space, model units: +x = the character's left, y = height above the ground, +z = forward.
// elbowOut: how strongly the elbow is kept outside and below the wrist (0..1).
const fs = require('fs'), path = require('path');
require('./rig-math.js'); require('./snatcher_anim.js');
const A = globalThis.SnatcherAnim, M = globalThis.RigMath;
const b = fs.readFileSync(path.join(__dirname, 'Snatcher.glb')), j = JSON.parse(b.slice(20, 20 + b.readUInt32LE(12)).toString());
const par = new Array(j.nodes.length).fill(-1); j.nodes.forEach((n, i) => (n.children || []).forEach(c => par[c] = i));
const nodes = j.nodes.map((n, i) => ({ name: (n.name || '').replace(/^mixamorig[:_]?/, ''), parent: par[i], t: n.translation || [0, 0, 0], r: n.rotation || [0, 0, 0, 1], s: n.scale || [1, 1, 1] }));
const rig = A.makeRig(nodes);
const [poseName, side, tx, ty, tz, eo] = process.argv.slice(2);
const target = [+tx, +ty + rig.groundY, +tz], elbowOut = eo == null ? 0.5 : +eo, sg = side === 'Left' ? 1 : -1;
const base = A.POSES[poseName];
if (!base) { console.error('poses: ' + Object.keys(A.POSES).join(', ')); process.exit(1); }
const arm0 = base.b[side + 'Arm'] || [0, 0, 0, 0], fore0 = base.b[side + 'ForeArm'] || [0, 0, 0, 0];
function at(v) {
  const spec = { ...base, b: { ...base.b, [side + 'Arm']: [v[0], v[1], v[2], arm0[3] || 0], [side + 'ForeArm']: [v[3], v[4], 0, fore0[3] || 0] } };
  const F = M.fk(rig.nodes, A.sampleClip(rig, { kind: 'oneshot', sample: () => spec }, 0));
  return { hand: F[rig.idx[side + 'Hand']].p, elbow: F[rig.idx[side + 'ForeArm']].p, head: F[rig.idx.Head].p };
}
function cost(v) {
  const { hand, elbow } = at(v);
  const d = Math.hypot(hand[0] - target[0], hand[1] - target[1], hand[2] - target[2]);
  const elbowIn = Math.max(0, sg * (hand[0] - elbow[0]) + 0.02), elbowHigh = Math.max(0, elbow[1] - hand[1] + 0.0);   // elbow should be outside and not above the wrist
  const limits = Math.max(0, v[3]) + Math.max(0, -150 - v[3]) + Math.max(0, Math.abs(v[4]) - 80) + Math.max(0, Math.abs(v[1]) - 70) + Math.max(0, Math.abs(v[2]) - 100) + Math.max(0, Math.abs(v[0]) - 175);
  return d * 100 + elbowOut * (elbowIn * 60 + elbowHigh * 25) + limits * 0.5;
}
let best = [arm0[0], arm0[1], arm0[2], fore0[0], fore0[1] || 0], bc = cost(best);
let seed = 12345; const rnd = () => (seed = (seed * 1103515245 + 12345) & 0x7fffffff) / 0x7fffffff;
for (let round = 0; round < 6; round++) {
  let cur = round === 0 ? best.slice() : [-(40 + 110 * rnd()), sg * (60 * rnd() - 30), sg * (70 * rnd() - 10), -(10 + 110 * rnd()), sg * (60 * rnd() - 50)], cc = cost(cur);
  for (let step = 24; step > 0.2; step *= 0.7)
    for (let it = 0; it < 30; it++) {
      let improved = false;
      for (let k = 0; k < 5; k++) for (const s of [step, -step]) { const t = cur.slice(); t[k] += s; const c = cost(t); if (c < cc) { cur = t; cc = c; improved = true; } }
      if (!improved) break;
    }
  if (cc < bc) { best = cur; bc = cc; }
}
const r = at(best), f = v => v.map(x => (x - 0).toFixed(3)).join(', ');
console.log(`${poseName} ${side}: wrist at [${r.hand[0].toFixed(3)}, ${(r.hand[1] - rig.groundY).toFixed(3)}, ${r.hand[2].toFixed(3)}] (target ${tx}, ${ty}, ${tz}; miss ${(Math.hypot(...r.hand.map((p, i) => p - target[i]))).toFixed(3)}), elbow [${r.elbow[0].toFixed(3)}, ${(r.elbow[1] - rig.groundY).toFixed(3)}, ${r.elbow[2].toFixed(3)}], head [${r.head[0].toFixed(3)}, ${(r.head[1] - rig.groundY).toFixed(3)}, ${r.head[2].toFixed(3)}]`);
console.log(`  ${side}Arm: [${best.slice(0, 3).map(Math.round).join(', ')}, ${arm0[3] || 0}], ${side}ForeArm: [${Math.round(best[3])}, ${Math.round(best[4])}, 0, ${fore0[3] || 0}]`);
