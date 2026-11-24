// Shared, dependency-free rig math used by the viewer AND the GLB/JSON exporter.
(function (G) {
  const D2R = Math.PI / 180;
  const qmul = (a, b) => [
    a[3]*b[0] + a[0]*b[3] + a[1]*b[2] - a[2]*b[1],
    a[3]*b[1] - a[0]*b[2] + a[1]*b[3] + a[2]*b[0],
    a[3]*b[2] + a[0]*b[1] - a[1]*b[0] + a[2]*b[3],
    a[3]*b[3] - a[0]*b[0] - a[1]*b[1] - a[2]*b[2]];
  const qconj = q => [-q[0], -q[1], -q[2], q[3]];
  const qnorm = q => { const l = Math.hypot(...q) || 1; return q.map(v => v / l); };
  const qaxis = (ax, deg) => { const h = deg * D2R / 2, s = Math.sin(h); return [ax[0]*s, ax[1]*s, ax[2]*s, Math.cos(h)]; };
  // Character-space delta: roll(Z) first, then pitch(X), then yaw(Y) — all world-fixed axes.
  // optional e[3] = pre-twist about world Y (= the bone's own long axis for hanging limbs), applied first
  const qdelta = e => qmul(qaxis([0,1,0], e[1] || 0), qmul(qaxis([1,0,0], e[0] || 0), qmul(qaxis([0,0,1], e[2] || 0), qaxis([0,1,0], e[3] || 0))));
  const qrot = (q, v) => { const p = qmul(qmul(q, [v[0], v[1], v[2], 0]), qconj(q)); return [p[0], p[1], p[2]]; };
  const qslerp = (a, b, t) => {
    let d = a[0]*b[0] + a[1]*b[1] + a[2]*b[2] + a[3]*b[3];
    if (d < 0) { b = b.map(v => -v); d = -d; }
    if (d > 0.9995) return qnorm(a.map((v, i) => v + (b[i] - v) * t));
    const th = Math.acos(d), s = Math.sin(th);
    const wa = Math.sin((1 - t) * th) / s, wb = Math.sin(t * th) / s;
    return a.map((v, i) => v * wa + b[i] * wb);
  };
  // nodes: [{name, parent (index|-1), t:[3], r:[4], s:[3]}]
  function restWorld(nodes) {
    const W = new Array(nodes.length);
    const get = i => {
      if (W[i]) return W[i];
      const n = nodes[i];
      if (n.parent < 0) return (W[i] = { r: n.r, s: n.s[0], p: n.t });
      const P = get(n.parent);
      return (W[i] = { r: qmul(P.r, n.r), s: P.s * n.s[0], p: add(P.p, scl(qrot(P.r, n.t), P.s)) });
    };
    nodes.forEach((_, i) => get(i));
    return W;
  }
  const add = (a, b) => [a[0]+b[0], a[1]+b[1], a[2]+b[2]];
  const scl = (a, s) => [a[0]*s, a[1]*s, a[2]*s];
  // FK with overridden local rotations / translations. locals: {index:{r,t}}
  function fk(nodes, locals) {
    const W = new Array(nodes.length);
    const get = i => {
      if (W[i]) return W[i];
      const n = nodes[i], L = locals[i] || {};
      const r = L.r || n.r, t = L.t || n.t;
      if (n.parent < 0) return (W[i] = { r, s: n.s[0], p: t });
      const P = get(n.parent);
      return (W[i] = { r: qmul(P.r, r), s: P.s * n.s[0], p: add(P.p, scl(qrot(P.r, t), P.s)) });
    };
    nodes.forEach((_, i) => get(i));
    return W;
  }
  G.RigMath = { D2R, qmul, qconj, qnorm, qaxis, qdelta, qrot, qslerp, restWorld, fk, add, scl };
})(typeof window !== 'undefined' ? window : globalThis);
