// Bakes the clips in snatcher_anim.js onto the rig of Snatcher.glb and writes
//   ../Snatcher_WeepingAngel.glb          model + original mixamo clip + the WA_* clips
//   ../snatcher_weeping_angel_anim.json   the same clips as plain data (used by json_to_unity_anim.py and the Unity importer)
// Usage:  node build_anim.js [--check] [--out <folder>] [--points <file.json>]
//   --check    bake only, print a summary and the foot-planting figures of the run, write nothing
//   --out      write the GLB and the JSON there instead of the model folder (previews)
//   --points   also write per-frame positions of a few joints (used by render_preview.py for the first-person camera)
const fs = require('fs'), path = require('path');
require('./rig-math.js');
require('./snatcher_anim.js');
const A = globalThis.SnatcherAnim;

const arg = name => { const i = process.argv.indexOf(name); return i > 0 ? process.argv[i + 1] : null; };
const HERE = __dirname, OUT = arg('--out') ? path.resolve(arg('--out')) : path.join(HERE, '..');
const strip = n => (n || '').replace(/^mixamorig[:_]?/, '');
const r5 = v => Math.round(v * 1e5) / 1e5;

function readGlb(file) {
  const b = fs.readFileSync(file);
  if (b.readUInt32LE(0) !== 0x46546c67) throw new Error('not a GLB: ' + file);
  const jsonLen = b.readUInt32LE(12);
  const json = JSON.parse(b.slice(20, 20 + jsonLen).toString('utf8'));
  const binStart = 20 + jsonLen;
  const binLen = b.readUInt32LE(binStart);
  return { json, bin: b.slice(binStart + 8, binStart + 8 + binLen) };
}

function writeGlb(file, json, bin) {
  let j = Buffer.from(JSON.stringify(json), 'utf8');
  if (j.length % 4) j = Buffer.concat([j, Buffer.alloc(4 - j.length % 4, 0x20)]);
  if (bin.length % 4) bin = Buffer.concat([bin, Buffer.alloc(4 - bin.length % 4)]);
  const head = Buffer.alloc(12), jh = Buffer.alloc(8), bh = Buffer.alloc(8);
  head.writeUInt32LE(0x46546c67, 0); head.writeUInt32LE(2, 4); head.writeUInt32LE(12 + 8 + j.length + 8 + bin.length, 8);
  jh.writeUInt32LE(j.length, 0); jh.writeUInt32LE(0x4e4f534a, 4);
  bh.writeUInt32LE(bin.length, 0); bh.writeUInt32LE(0x004e4942, 4);
  fs.writeFileSync(file, Buffer.concat([head, jh, j, bh, bin]));
}

const src = readGlb(path.join(HERE, 'Snatcher.glb'));
const gn = src.json.nodes;
const parent = new Array(gn.length).fill(-1);
gn.forEach((n, i) => (n.children || []).forEach(c => parent[c] = i));
const nodes = gn.map((n, i) => ({ name: strip(n.name), parent: parent[i], t: n.translation || [0, 0, 0], r: n.rotation || [0, 0, 0, 1], s: n.scale || [1, 1, 1] }));

const baked = A.bake(nodes);
const animated = Object.keys(baked.clips[0].tracks).map(Number);
const hips = baked.rig.hips;

console.log(`rig: ${nodes.length} nodes, ${animated.length} animated joints, ground y ${baked.rig.groundY.toFixed(4)}`);
const ground = baked.rig.groundY;
for (const c of baked.clips) {
  const low = Math.min(...['LeftToeBase', 'RightToeBase', 'LeftToe_End', 'RightToe_End'].flatMap(k => c.points[k].map(p => p[1]))) - ground;
  const heel = Math.min(...['LeftFoot', 'RightFoot'].flatMap(k => c.points[k].map(p => p[1]))) - 0.04 - ground;
  console.log(`  ${c.name.padEnd(20)} ${c.kind.padEnd(8)} ${c.duration.toFixed(3)} s  ${String(c.times.length).padStart(3)} frames | lowest toe ${low.toFixed(3)}, heel ${heel.toFixed(3)} above ground | head ${c.points.Head[0].map(v => v.toFixed(2)).join(',')}`);
  if (c.kind === 'loop') {
    // Foot planting: while a ball of the foot is on the ground it must travel back at the clip's natural speed.
    for (const side of ['Left', 'Right']) {
      const P = c.points[side + 'ToeBase'], dt = c.times[1] - c.times[0], vel = [];
      for (let f = 0; f < P.length - 1; f++) if (P[f][1] - ground < 0.004 && P[f + 1][1] - ground < 0.004) vel.push((P[f + 1][2] - P[f][2]) / dt);
      const mean = vel.reduce((a, b) => a + b, 0) / vel.length;
      console.log(`      ${side} foot on the ground ${vel.length} frames: speed ${(-mean).toFixed(3)} (min ${(-Math.max(...vel)).toFixed(3)}, max ${(-Math.min(...vel)).toFixed(3)}) model units/s, made for ${c.naturalSpeed}`);
    }
  }
}
if (arg('--points')) {
  const pts = {};
  for (const c of baked.clips) pts[c.name] = { times: c.times, ground, ...Object.fromEntries(['Head', 'Mouth', 'LeftHand', 'RightHand', 'Hips'].map(k => [k, c.points[k]])) };
  fs.writeFileSync(path.resolve(arg('--points')), JSON.stringify(pts));
}
if (process.argv.includes('--check')) process.exit(0);
fs.mkdirSync(OUT, { recursive: true });

// ---------- JSON ----------
const joints = nodes.map((n, i) => i).filter(i => nodes[i].name !== 'Armature' && !nodes[i].name.startsWith('Mesh'));
const data = {
  format: 'snatcher-weeping-angel-anim/2',
  model: 'Snatcher.glb',
  rig: 'Mixamo humanoid (prefix mixamorig:), 65 joints, parent node "Armature" (rot +90 X, scale 0.01)',
  space: 'glTF 2.0 node-local TRS: right-handed, Y-up, quaternion x,y,z,w. Convert to Unity with the same handedness flip your importer used (glTFast: pos(-x,y,z) rot(x,-y,-z,w); UnityGLTF: pos(x,y,-z) rot(-x,-y,z,w)). SnatcherAnimJsonImporter auto-detects this from the rest pose.',
  fps: A.FPS,
  rest: joints.map(i => ({ bone: gn[i].name, parent: gn[nodes[i].parent].name, rot: nodes[i].r.map(r5), pos: nodes[i].t.map(r5) })),
  clips: baked.clips.map(c => ({
    name: c.name, kind: c.kind, loop: c.loop, duration: r5(c.duration), usage: c.band || '', description: c.desc || '',
    naturalSpeed: c.naturalSpeed || 0,
    events: (c.events || []).map(([t, name]) => ({ t, name })),
    times: c.times.map(r5),
    bones: animated.map(i => ({ bone: gn[i].name, rot: c.tracks[i].r.flat().map(v => Math.round(v * 1e6) / 1e6), pos: c.tracks[i].t ? c.tracks[i].t.flat().map(r5) : [] }))
  })),
  poseAuthoring: Object.entries(A.POSES).map(([name, p]) => ({ pose: name, label: p.label || '', deltas: p.b, hips: p.hips, hands: p.hands || null, air: p.air || 0, off: p.off || [0, 0, 0] }))
};
fs.writeFileSync(path.join(OUT, 'snatcher_weeping_angel_anim.json'), JSON.stringify(data));

// ---------- GLB ----------
const json = JSON.parse(JSON.stringify(src.json));
json.asset.generator = 'Snatcher Weeping-Angel anim baker (on top of ' + src.json.asset.generator + ')';
json.animations = (json.animations || []).filter(a => !a.name.startsWith('WA_'));
const chunks = [src.bin];
let offset = src.bin.length;
const pad = () => { if (offset % 4) { const p = Buffer.alloc(4 - offset % 4); chunks.push(p); offset += p.length; } };
function accessor(values, type, comps, minmax) {
  pad();
  const buf = Buffer.alloc(values.length * 4);
  values.forEach((v, i) => buf.writeFloatLE(v, i * 4));
  chunks.push(buf);
  json.bufferViews.push({ buffer: 0, byteOffset: offset, byteLength: buf.length });
  offset += buf.length;
  const acc = { bufferView: json.bufferViews.length - 1, componentType: 5126, count: values.length / comps, type };
  if (minmax) { acc.min = [Math.min(...values)]; acc.max = [Math.max(...values)]; }
  json.accessors.push(acc);
  return json.accessors.length - 1;
}
for (const c of baked.clips) {
  const input = accessor(c.times, 'SCALAR', 1, true);
  const anim = { name: c.name, channels: [], samplers: [] };
  const add = (node, pathName, output) => {
    anim.samplers.push({ input, interpolation: 'LINEAR', output });
    anim.channels.push({ sampler: anim.samplers.length - 1, target: { node, path: pathName } });
  };
  for (const i of animated) add(i, 'rotation', accessor(c.tracks[i].r.flat(), 'VEC4', 4));
  add(hips, 'translation', accessor(c.tracks[hips].t.flat(), 'VEC3', 3));
  json.animations.push(anim);
}
pad();
const bin = Buffer.concat(chunks);
json.buffers[0].byteLength = bin.length;
writeGlb(path.join(OUT, 'Snatcher_WeepingAngel.glb'), json, bin);
console.log('wrote Snatcher_WeepingAngel.glb (' + (fs.statSync(path.join(OUT, 'Snatcher_WeepingAngel.glb')).size / 1e6).toFixed(2) + ' MB) and snatcher_weeping_angel_anim.json');
