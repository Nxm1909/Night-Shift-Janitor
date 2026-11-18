// Snatcher — Weeping-Angel animation set, version 2 ("almost a person"). Pure data + baker (no three.js).
//
// Design: it stands, walks and reaches like a tall person, with one thing wrong each time (the head tilt, the arms that
// hang too still, the way it bends down to your eye level). No mid-air or cartoon action poses: its feet are always
// planted and its weight is believable, so the only unnatural thing is that it is closer every time you look.
//
// Pose values are DELTAS in degrees, expressed in character space at the rest pose, FK-style
// (each joint's delta is relative to its parent, about the character's axes as they are at rest).
//   x+ : top of the bone tips FORWARD (torso bends forward, a hanging arm or leg swings BACK, knee flexes, toes point down)
//   y+ : yaw toward the character's LEFT
//   z+ : roll, top toward the character's RIGHT (a hanging left arm swings OUTWARD, the head tilts to its right shoulder)
// Applied order: roll(z) -> pitch(x) -> yaw(y), world-fixed axes. Optional 4th value = pre-twist about the bone's long axis.
// Finger entries use the bone's LOCAL axes: [curl, 0, spread].
// Character space: +Z forward, +X the character's left, +Y up. Model units: the model is about 1.0 tall.
(function (G) {
  const M = G.RigMath;
  const D2R = Math.PI / 180, R2D = 180 / Math.PI;
  const FINGERS = ['Index', 'Middle', 'Ring', 'Pinky'];
  const SPREAD_W = { Index: 1, Middle: 0.15, Ring: -0.55, Pinky: -1 };
  // hand(side, [c1,c2,c3], spread, thumb) -> finger local deltas for one hand
  function hand(side, c, spread, thumb) {
    const out = {}, sg = side === 'Left' ? 1 : -1;
    FINGERS.forEach(f => {
      out[side + 'Hand' + f + '1'] = [c[0], 0, sg * spread * SPREAD_W[f]];
      out[side + 'Hand' + f + '2'] = [c[1], 0, 0];
      out[side + 'Hand' + f + '3'] = [c[2], 0, 0];
    });
    const t = thumb ?? 15;
    out[side + 'HandThumb1'] = [t * 0.5, 0, 0];
    out[side + 'HandThumb2'] = [t, 0, 0];
    out[side + 'HandThumb3'] = [t, 0, 0];
    return out;
  }
  const mir = e => e.length > 3 ? [e[0], -e[1], -e[2], -e[3]] : [e[0], -e[1], -e[2]];
  const clamp01 = u => Math.min(1, Math.max(0, u));
  const smooth = u => { u = clamp01(u); return u * u * (3 - 2 * u); };
  const smoother = u => { u = clamp01(u); return u * u * u * (u * (u * 6 - 15) + 10); };

  // ---------- rig measurements (rest pose, model units; see build_anim.js --check) ----------
  const THIGH = 0.2787, SHIN = 0.2665;          // hip joint -> knee -> ankle
  const FOOT = 0.0807, FOOT0 = 29.4;            // ankle -> ball of the foot, and its angle below horizontal at rest
  const THIGH0 = 1.44, SHIN0 = -2.32;           // rest lean of the thigh / shin from vertical (forward +)
  const HIP_DROP = 0.0241;                      // hip joints sit this far below the Hips node
  const STAND_HIP = 0.5855;                     // hip-joint height above the ground when standing straight

  // Hand shapes: [[curl1, curl2, curl3], spread, thumb]
  const RELAXED = [[16, 26, 22], 4, 20], CLAW = [[-6, 40, 50], 26, 12], SPLAY = [[-14, 14, 18], 34, 4], CHOKE_HAND = [[30, 72, 76], 8, 50];
  const DROOP = [[8, 16, 14], 6, 10];      // long fingers hanging loose, claws pointing at the ground

  // ---------- legs by inverse kinematics: feet are placed, never guessed ----------
  // Sagittal 2-bone IK. hip / ankle = [height above ground, forward]. Returns angles in degrees from straight down, forward +.
  function legAngles(hip, ankle) {
    const dy = hip[0] - ankle[0], dz = ankle[1] - hip[1];
    const d = Math.min(Math.hypot(dy, dz), THIGH + SHIN - 1e-4);
    const alpha = Math.atan2(dz, dy);
    const beta = Math.acos(clamp(-1, 1, (THIGH * THIGH + d * d - SHIN * SHIN) / (2 * THIGH * d)));
    const flex = Math.PI - Math.acos(clamp(-1, 1, (THIGH * THIGH + SHIN * SHIN - d * d) / (2 * THIGH * SHIN)));
    return { thigh: (alpha + beta) * R2D, shin: (alpha + beta - flex) * R2D, flex: flex * R2D };
  }
  function clamp(lo, hi, v) { return Math.min(hi, Math.max(lo, v)); }
  // foot = { z: ball of the foot forward of the hip joints, y: ball height above the ground, f: foot pitch (toes down +),
  //          toe: toe joint (default keeps the toes flat on the ground while the heel is up), out: thigh turned outward (deg) }
  // hipsPitch = the Hips x delta of the same pose. hipH = hip-joint height above the ground.
  function leg(side, hipsPitch, hipH, foot) {
    const f = foot.f || 0, a = (FOOT0 + f) * D2R;
    const ankle = [(foot.y || 0) + FOOT * Math.sin(a), foot.z - FOOT * Math.cos(a)];
    const g = legAngles([hipH, 0], ankle);
    const sg = side === 'Left' ? 1 : -1, out = foot.out || 0, wide = foot.wide || 0;
    return {
      [side + 'UpLeg']: [THIGH0 - g.thigh - hipsPitch, sg * out, sg * wide],
      [side + 'Leg']: [(g.thigh - g.shin) - (THIGH0 - SHIN0), 0, 0],
      [side + 'Foot']: [f + g.shin - SHIN0, 0, -sg * wide],
      [side + 'ToeBase']: [foot.toe ?? -Math.max(0, f), 0, 0]
    };
  }
  // Both legs for a planted pose. hipH is the hip-joint height; the Hips node height follows from it.
  function legs(hipsPitch, hipH, left, right) {
    return { ...leg('Left', hipsPitch, hipH, left), ...leg('Right', hipsPitch, hipH, right) };
  }
  const hipsNodeHeight = (hipH, hipsPitch) => hipH + HIP_DROP * Math.cos(hipsPitch * D2R);

  // ---------- the stalk: modelled on the Therizinosaurus of Tempus Triad ----------
  // What the reference footage shows (frame-by-frame, see README section 8):
  //  * far away it stands TALL and almost upright, neck straight up, head bowed to look down at you, the long arms
  //    hanging limp in front of the thighs with the claws drooping; it sways a little and barely seems to move;
  //  * it walks in slow, heavy, deliberate strides (one step every ~0.7-0.9 s) on its toes; the head floats level
  //    while the body rocks under it, and the hanging arms swing like pendulums a beat behind the body;
  //  * coming close it folds forward over several seconds: the torso tips down, the neck reaches out with the face
  //    still on you, the arms rise from hanging to reaching forward at chest height with the claws spread.
  // Two loops share one timing (same cycle, same foot phases) so Unity can blend them by distance (Animator float
  // "Menace": 0 = CALM far away, 1 = FERAL close). The cycle is slow on purpose: the root still moves at the full
  // hunt speed, so the body glides faster than its steps suggest - it looks slow and covers ground fast.
  const GAIT = { T: 1.3, duty: 0.42, front: 0.5 };
  const STYLES = {
    calm: { stride: 0.46, hipH: 0.53, bounce: 0.008, lift: 0.11, heel: 12, pitch: 5, out: 0, wide: 1 },
    feral: { stride: 0.6, hipH: 0.45, bounce: 0.022, lift: 0.21, heel: 26, pitch: 28, out: 0, wide: 2 }
  };
  // Ball of the foot relative to the hip joints, u in [0,1): 0 = foot strike. Stance: straight back, on the toes.
  function stalkFoot(u, st) {
    const S = st.stride, zf = S * GAIT.front, zb = zf - S, d = GAIT.duty;
    if (u < d) {
      const s = u / d, push = clamp01((s - 0.5) / 0.5);
      return { z: zf - S * s, y: 0, f: st.heel + (48 - st.heel) * push * push, toe: -st.heel * 0.6, stance: true };
    }
    const s = (u - d) / (1 - d), m = -(S / d) * (1 - d);       // tangents = stance velocity -> C1 at both ends
    const s2 = s * s, s3 = s2 * s;
    const z = (2 * s3 - 3 * s2 + 1) * zb + (s3 - 2 * s2 + s) * m + (-2 * s3 + 3 * s2) * zf + (s3 - s2) * m;
    // a high, slow knee lift: the foot hangs in the air for most of the swing
    const y = st.lift * Math.pow(Math.sin(Math.PI * Math.pow(s, 0.75)), 1.6);
    const f = s < 0.25 ? 48 + 14 * Math.sin(Math.PI / 2 * s / 0.25) : st.heel + (62 - st.heel) * (1 - smooth((s - 0.25) / 0.6));
    return { z, y, f, toe: -f * 0.3, stance: false };
  }
  // Loop-safe "twitch": integer harmonics of the cycle, so the last frame meets the first.
  const twitch = (w, a, k1, k2, k3, p) =>
    a * (0.55 * Math.sin(k1 * w + p) + 0.3 * Math.sin(k2 * w + 2 * p + 1) + 0.15 * Math.sin(k3 * w + 3 * p + 2));

  function stalkPose(t, style) {
    const st = STYLES[style], feral = style === 'feral';
    const ph = ((t / GAIT.T) % 1 + 1) % 1, w = 2 * Math.PI * ph;
    const c = Math.cos(w), s = Math.sin(w);                // c = +1 at left foot strike (left leg forward)
    const lag = k => Math.cos(w - k);                      // pendulum delay for the hanging arms
    const pitch = st.pitch + (feral ? 2.5 : 1) * Math.cos(2 * w + 0.6);
    const hipH = st.hipH - st.bounce * Math.cos(2 * (w - Math.PI * GAIT.duty));   // lowest at mid-stance
    const sway = feral ? 8 : 5;                            // the body rocks; neck and head take it back out
    const L = stalkFoot(ph, st), R = stalkFoot((ph + 0.5) % 1, st);
    const legsOut = { ...leg('Left', pitch, hipH, { ...L, out: st.out, wide: st.wide }),
      ...leg('Right', pitch, hipH, { ...R, out: st.out, wide: st.wide }) };

    if (!feral) {
      // CALM: tall and patient. Head bowed and floating level, arms hanging long in front, claws drooping.
      return {
        hips: [pitch, -sway * c, 2.2 * s], hipH,
        b: {
          Spine: [2, 2 * c, -1 * s], Spine1: [3, 2 * c, -0.8 * s], Spine2: [5, 2 * c, -0.5 * s],
          Neck: [6 + 1 * Math.cos(2 * w), 0.5 * c, 0.6 * s], Head: [10, 0.5 * c, 9 + 1.5 * Math.sin(w + 0.4)],
          LeftShoulder: [0, -9, -5], RightShoulder: [0, 9, 5],
          LeftArm: [-12 + 7 * lag(0.9), 0, 6, -12], LeftForeArm: [-14 + 5 * lag(1.7), 0, 0, -18], LeftHand: [-14 + 5 * lag(2.4), 0, 0],
          RightArm: [-12 - 7 * lag(0.9), 0, -6, 12], RightForeArm: [-14 - 5 * lag(1.7), 0, 0, 18], RightHand: [-14 - 5 * lag(2.4), 0, 0],
          ...legsOut
        },
        hands: { L: DROOP, R: DROOP }
      };
    }
    // FERAL: folded forward and low, neck reaching, face locked on you and tilted, arms up and reaching in turn,
    // claws spread and flexing, the head jerking in small irregular snaps.
    const reachL = 10 * lag(0.6), reachR = -10 * lag(0.6);
    const flexL = 10 * Math.sin(3 * w), flexR = 10 * Math.sin(3 * w + 2.1);
    return {
      hips: [pitch, -sway * c, 3 * s], hipH,
      b: {
        Spine: [12, 3 * c, -1.5 * s], Spine1: [12, 3 * c, -1 * s], Spine2: [7, 3.5 * c, -0.5 * s],
        Neck: [-24 + 2 * Math.cos(2 * w) + twitch(w, 3, 5, 9, 13, 0), 1.5 * c + twitch(w, 4, 7, 11, 17, 1), 5],
        Head: [-21 + twitch(w, 5, 6, 11, 15, 2), 1 * c + twitch(w, 7, 5, 13, 19, 3), 27 + twitch(w, 9, 4, 9, 14, 4)],
        LeftShoulder: [0, -22, 17], RightShoulder: [0, 22, -17],
        LeftArm: [-92 + reachL, 0, 24, -10], LeftForeArm: [-24 + 10 * lag(1.3), 0, 0, -30], LeftHand: [34 + 6 * lag(2), 0, 0],
        RightArm: [-92 + reachR, 0, -24, 10], RightForeArm: [-24 - 10 * lag(1.3), 0, 0, 30], RightHand: [34 - 6 * lag(2), 0, 0],
        ...legsOut
      },
      hands: { L: [[-12, 32 + flexL, 44 + flexL], 32, 6], R: [[-12, 32 + flexR, 44 + flexR], 32, 6] }
    };
  }

  const RUN = { T: GAIT.T, v: 2.5 };       // kept for older tooling: cycle length and the hunt speed in model units/s
  const CLIPS = [
    { name: 'WA_Hunt_Loop', kind: 'loop', duration: GAIT.T, naturalSpeed: RUN.v, band: 'Unobserved, far (Menace 0)',
      desc: 'Calm stalk: tall, head bowed, arms hanging, slow heavy strides (Tempus Triad Therizinosaurus).',
      sample: t => stalkPose(t, 'calm') },
    { name: 'WA_Hunt_Feral', kind: 'loop', duration: GAIT.T, naturalSpeed: RUN.v, band: 'Unobserved, close (Menace 1)',
      desc: 'Feral stalk: folded forward, neck reaching, arms up with spread claws, twitching head. Same timing as the calm loop.',
      sample: t => stalkPose(t, 'feral') }
  ];
  // ---------- BAKER ----------
  const FPS = 60;
  const GROUND_PTS = [['LeftToeBase', 0], ['LeftToe_End', 0], ['LeftFoot', 0.04], ['RightToeBase', 0], ['RightToe_End', 0], ['RightFoot', 0.04],
    ['LeftHand', 0.015], ['RightHand', 0.015], ['LeftHandMiddle4', 0.006], ['RightHandMiddle4', 0.006], ['LeftHandIndex4', 0.006], ['RightHandIndex4', 0.006],
    ['LeftLeg', 0.03], ['RightLeg', 0.03], ['Head', 0.06], ['Spine2', 0.07]];

  function makeRig(nodes) {
    const idx = {}; nodes.forEach((n, i) => idx[n.name] = i);
    const hips = idx.Hips, arm = nodes[hips].parent;
    const base = nodes.map(n => ({ ...n }));
    base[hips].t = [0, -1.56, -54.55];              // standing height taken from the source mixamo clip
    const W = M.restWorld(base);
    const groundY = Math.min(...GROUND_PTS.slice(0, 6).map(([n, o]) => W[idx[n]].p[1] - o));
    return { nodes: base, idx, hips, arm, W, groundY };
  }

  // pose spec -> local rotations (+ Hips translation). With hipH the Hips are placed exactly (IK-planted feet);
  // without it the pose is dropped onto the ground by its lowest point (+ air).
  function solve(rig, spec) {
    const { nodes, idx, hips, arm, W } = rig, locals = {};
    const D = { ...spec.b, Hips: spec.hips };
    for (const k in D) {
      const i = idx[k]; if (i == null) continue;
      const Wr = W[i].r;
      locals[i] = { r: M.qnorm(M.qmul(nodes[i].r, M.qmul(M.qconj(Wr), M.qmul(M.qdelta(D[k]), Wr)))) };
    }
    if (spec.hands) {
      const loc = { ...hand('Left', ...spec.hands.L), ...hand('Right', ...spec.hands.R) };
      for (const k in loc) { const i = idx[k]; if (i == null) continue; const v = loc[k]; locals[i] = { r: M.qnorm(M.qmul(nodes[i].r, M.qmul(M.qaxis([1, 0, 0], v[0]), M.qaxis([0, 0, 1], v[2])))) }; }
    }
    const A = W[arm], hp = W[hips].p, off = spec.off || [0, 0, 0];
    const setHipsWorld = p => M.scl(M.qrot(M.qconj(A.r), [p[0] - A.p[0], p[1] - A.p[1], p[2] - A.p[2]]), 1 / A.s);
    const wp = [hp[0] + off[0], hp[1], hp[2] + off[2]];
    (locals[hips] ||= {}).t = setHipsWorld(wp);
    if (spec.hipH != null) wp[1] = rig.groundY + hipsNodeHeight(spec.hipH, spec.hips[0]);
    else {
      const F = M.fk(nodes, locals);
      let minY = Infinity;
      GROUND_PTS.forEach(([n, o]) => { const y = F[idx[n]].p[1] - o; if (y < minY) minY = y; });
      wp[1] += rig.groundY + (spec.air || 0) - minY;
    }
    locals[hips].t = setHipsWorld(wp);
    return locals;
  }

  const specAt = (clip, t) => clip.sample(t);
  const sampleClip = (rig, clip, t) => solve(rig, specAt(clip, t));

  // Bake every clip at FPS -> { name, duration, loop, times[], tracks: {nodeIndex: {r:[[x,y,z,w]...], t?:[[x,y,z]...]}}, points }
  // points: character-space positions per frame of a few joints (preview camera, diagnostics).
  function bake(nodes) {
    const rig = makeRig(nodes);
    const animated = Object.keys(rig.idx).filter(n => n !== 'Armature' && !n.startsWith('Mesh') && !/_End$|4$/.test(n)).map(n => rig.idx[n]);
    const WATCH = ['Head', 'HeadTop_End', 'LeftHand', 'RightHand', 'LeftToeBase', 'RightToeBase', 'LeftFoot', 'RightFoot', 'Hips', 'LeftToe_End', 'RightToe_End'];
    return { rig, clips: CLIPS.map(c => {
      const dur = c.kind === 'pose' ? 1 / 30 : c.duration;
      const n = c.kind === 'pose' ? 2 : Math.round(dur * FPS) + 1;
      const times = [], tracks = {}, points = {};
      animated.forEach(i => tracks[i] = { r: [] }); tracks[rig.hips].t = [];
      WATCH.forEach(k => points[k] = []); points.Mouth = [];
      for (let f = 0; f < n; f++) {
        const t = c.kind === 'pose' ? f / 30 : Math.min(dur, f * dur / (n - 1));
        times.push(t);
        const L = sampleClip(rig, c, c.kind === 'pose' ? 0 : (c.kind === 'loop' && f === n - 1 ? 0 : t));   // a loop ends exactly where it starts
        animated.forEach(i => tracks[i].r.push((L[i] && L[i].r) || rig.nodes[i].r));
        tracks[rig.hips].t.push(L[rig.hips].t);
        const F = M.fk(rig.nodes, L);
        WATCH.forEach(k => points[k].push(F[rig.idx[k]].p));
        const H = F[rig.idx.Head];
        points.Mouth.push(M.add(H.p, M.scl(M.qrot(H.r, [0, 3.5, 7]), H.s)));
      }
      // keep quaternion hemisphere continuous
      for (const i in tracks) { const r = tracks[i].r; for (let f = 1; f < r.length; f++) { const a = r[f - 1], b = r[f]; if (a[0]*b[0]+a[1]*b[1]+a[2]*b[2]+a[3]*b[3] < 0) r[f] = b.map(v => -v); } }
      return { name: c.name, kind: c.kind, loop: c.kind === 'loop', duration: dur, times, tracks, points, desc: c.desc, band: c.band, events: c.events || [], naturalSpeed: c.naturalSpeed || 0 };
    }) };
  }

  G.SnatcherRun = { CLIPS, FPS, RUN, bake, sampleClip, makeRig };
})(typeof window !== 'undefined' ? window : globalThis);
