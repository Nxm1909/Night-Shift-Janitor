// Bakes the stalk loops of snatcher_run.js (WA_Hunt_Loop = calm, WA_Hunt_Feral = feral) onto the rig of Snatcher.glb.
//   node build_run.js --json <file>     clips as data for json_to_unity_anim.py (same format as snatcher_weeping_angel_anim.json)
//   node build_run.js --glb <file>      Snatcher.glb + these clips, for render_preview.py
//   node build_run.js --points <file>   per-frame joint positions (render_preview.py)
//   node build_run.js --check           print the foot figures only
// Typical:  node build_run.js --json run.json && python json_to_unity_anim.py --json run.json --only WA_Hunt_Loop WA_Hunt_Feral
const fs = require('fs'), path = require('path');
require('./rig-math.js');
require('./snatcher_run.js');
const R = globalThis.SnatcherRun;

const arg = name => { const i = process.argv.indexOf(name); return i > 0 ? process.argv[i + 1] : null; };
const HERE = __dirname;
const strip = n => (n || '').replace(/^mixamorig[:_]?/, '');
const r5 = v => Math.round(v * 1e5) / 1e5;

function readGlb(file) {
  const b = fs.readFileSync(file);
  if (b.readUInt32LE(0) !== 0x46546c67) throw new Error('not a GLB: ' + file);
  const jsonLen = b.readUInt32LE(12);
  const json = JSON.parse(b.slice(20, 20 + jsonLen).toString('utf8'));
  const binStart = 20 + jsonLen;
  return { json, bin: b.slice(binStart + 8, binStart + 8 + b.readUInt32LE(binStart)) };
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
const baked = R.bake(nodes);
const animated = Object.keys(baked.clips[0].tracks).map(Number);
const hips = baked.rig.hips, ground = baked.rig.groundY;

for (const c of baked.clips) {
  const dt = c.times[1] - c.times[0];
  console.log(`${c.name.padEnd(16)} ${c.duration.toFixed(2)} s, ${c.times.length} frames, head height ${(c.points.Head[0][1] - ground).toFixed(3)}`);
  for (const side of ['Left', 'Right']) {
    const P = c.points[side + 'ToeBase'], vel = [];
    let lowest = Infinity;
    for (let f = 0; f < P.length - 1; f++) {
      lowest = Math.min(lowest, P[f][1] - ground);
      if (P[f][1] - ground < 0.004 && P[f + 1][1] - ground < 0.004) vel.push((P[f + 1][2] - P[f][2]) / dt);
    }
    const mean = vel.length ? vel.reduce((a, b) => a + b, 0) / vel.length : 0;
    console.log(`   ${side} toe lowest ${lowest.toFixed(3)} above ground, planted ${vel.length} frames at ${(-mean).toFixed(2)} u/s ` +
      `(root ${c.naturalSpeed} u/s -> glide x${(c.naturalSpeed / Math.max(0.01, -mean)).toFixed(1)})`);
  }
}
if (process.argv.includes('--check')) process.exit(0);

if (arg('--points')) {
  const pts = {};
  for (const c of baked.clips) pts[c.name] = { times: c.times, ground, ...Object.fromEntries(['Head', 'Mouth', 'LeftHand', 'RightHand', 'Hips'].map(k => [k, c.points[k]])) };
  fs.writeFileSync(path.resolve(arg('--points')), JSON.stringify(pts));
}

if (arg('--json')) {
  const joints = nodes.map((n, i) => i).filter(i => nodes[i].name !== 'Armature' && !nodes[i].name.startsWith('Mesh'));
  const data = {
    format: 'snatcher-weeping-angel-anim/2', model: 'Snatcher.glb', fps: R.FPS,
    rest: joints.map(i => ({ bone: gn[i].name, parent: gn[nodes[i].parent].name, rot: nodes[i].r.map(r5), pos: nodes[i].t.map(r5) })),
    clips: baked.clips.map(c => ({
      name: c.name, kind: c.kind, loop: c.loop, duration: r5(c.duration), usage: c.band || '', description: c.desc || '',
      naturalSpeed: c.naturalSpeed || 0, events: [], times: c.times.map(r5),
      bones: animated.map(i => ({ bone: gn[i].name, rot: c.tracks[i].r.flat().map(v => Math.round(v * 1e6) / 1e6), pos: c.tracks[i].t ? c.tracks[i].t.flat().map(r5) : [] }))
    }))
  };
  fs.writeFileSync(path.resolve(arg('--json')), JSON.stringify(data));
  console.log('wrote ' + arg('--json'));
}

if (arg('--glb')) {
  const json = JSON.parse(JSON.stringify(src.json));
  json.animations = [];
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
  writeGlb(path.resolve(arg('--glb')), json, bin);
  console.log('wrote ' + arg('--glb'));
}
