// Snatcher — Weeping-Angel animation set. Pure data + baker (no three.js).
// Pose values are DELTAS in degrees, expressed in character space at the rest pose,
// FK-style (each joint's delta is applied as if all its parents were still at rest).
//   x+ : top of the bone tips FORWARD (torso bends forward, hanging arm swings BACK, knee flexes)
//   y+ : yaw toward the character's LEFT
//   z+ : roll, top toward character's RIGHT (hanging left arm swings OUTWARD)
// Applied order: roll(z) -> pitch(x) -> yaw(y), world-fixed axes.
// Finger entries use the bone's LOCAL axes: [curl, 0, spread].
(function (G) {
  const M = G.RigMath;
  const FINGERS = ['Index', 'Middle', 'Ring', 'Pinky'];
  const SPREAD_W = { Index: 1, Middle: 0.15, Ring: -0.55, Pinky: -1 };
  // claw(c1,c2,c3,spread,thumb) -> finger local deltas for one hand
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

  // ---------- POSE LIBRARY ----------
  const P = {};
  // Shoulder: elevation z+, protraction y- (left; mirrored on right). Arm 4th value = pre-twist (negative = palm turns medial on the left).
  // Hand: x- flexes toward the palm, x+ extends (back of hand).
  P.Weep = {
    label: 'Weep — che mặt', hips: [8, 0, 0],
    b: { Spine: [10, 0, 0], Spine1: [10, 0, 0], Spine2: [8, 0, 0], Neck: [22, 0, 0], Head: [18, 0, -6],
      LeftShoulder: [0, -14, 12], RightShoulder: [0, 14, -12],
      LeftArm: [-38, -30, 8], LeftForeArm: [-128, -22, 0], LeftHand: [-10, 0, 0],
      RightArm: [-38, 30, -8], RightForeArm: [-128, 22, 0], RightHand: [-10, 0, 0],
      LeftUpLeg: [-12, 0, 2], LeftLeg: [18, 0, 0], LeftFoot: [-14, 0, 0],
      RightUpLeg: [-12, 0, -2], RightLeg: [18, 0, 0], RightFoot: [-14, 0, 0] },
    hands: { L: [[5, 22, 18], 6, 25], R: [[5, 22, 18], 6, 25] }
  };
  P.Lurk = {
    label: 'Lurk — rình, gãy cổ', hips: [12, -12, 4],
    b: { Spine: [18, 0, 0], Spine1: [18, 6, 0], Spine2: [16, 6, -6], Neck: [-22, 8, 0], Head: [-18, 18, 62],
      LeftShoulder: [0, -16, -8], RightShoulder: [0, 20, -24],
      LeftArm: [-58, 4, 8], LeftForeArm: [-14, 0, 0, -45], LeftHand: [-18, 0, 0],
      RightArm: [-78, 6, -14], RightForeArm: [-26, 0, 0, 45], RightHand: [-24, 0, 0],
      LeftUpLeg: [-48, 0, 10], LeftLeg: [62, 0, 0], LeftFoot: [-26, 0, 0],
      RightUpLeg: [-32, 0, -8], RightLeg: [48, 0, 0], RightFoot: [-28, 0, 0] },
    hands: { L: [[10, 28, 30], 10, 20], R: [[4, 18, 22], 16, 15] }
  };
  P.Crawl = {
    label: 'Crawl — bò sát đất', hips: [70, 0, 0],
    b: { Spine: [6, 0, 0], Spine1: [-4, 0, 0], Spine2: [-12, 0, 0], Neck: [-38, -6, 0], Head: [-34, -10, -38],
      LeftShoulder: [0, -10, 14], RightShoulder: [0, 18, -26],
      LeftArm: [-64, 0, 10, -20], LeftForeArm: [0, 0, 0, -30], LeftHand: [78, 0, 0],
      RightArm: [-150, 8, -14, 40], RightForeArm: [-64, 0, 0, 50], RightHand: [30, 0, 0],
      LeftUpLeg: [-118, 0, 34], LeftLeg: [138, 0, 0], LeftFoot: [-56, 0, 0],
      RightUpLeg: [-96, 0, -30], RightLeg: [128, 0, 0], RightFoot: [-60, 0, 0] },
    hands: { L: [[-10, 22, 32], 24, 10], R: [[22, 62, 70], 18, 30] }
  };
  P.Stalk = {
    label: 'Stalk — thủ thế vồ', hips: [26, 10, 0],
    b: { Spine: [14, 0, 0], Spine1: [14, -6, 0], Spine2: [6, -8, 4], Neck: [-30, -6, 0], Head: [-26, -8, -22],
      LeftShoulder: [0, -20, 12], RightShoulder: [0, -6, -22],
      LeftArm: [-128, 14, 12, -30], LeftForeArm: [-22, 0, 0, -55], LeftHand: [28, 0, 0],
      RightArm: [24, -10, -58, 20], RightForeArm: [-104, 0, 0, 30], RightHand: [30, 0, 0],
      LeftUpLeg: [-96, 0, 18], LeftLeg: [118, 0, 0], LeftFoot: [-46, 0, 0],
      RightUpLeg: [-70, 0, -20], RightLeg: [112, 0, 0], RightFoot: [-62, 0, 0] },
    hands: { L: [[-14, 46, 56], 28, 10], R: [[18, 58, 66], 20, 30] }
  };
  P.Charge = {
    label: 'Charge — lao tới giữa bước', hips: [50, -12, 0],
    b: { Spine: [10, -4, 0], Spine1: [6, -4, 0], Spine2: [-2, -4, 0], Neck: [-24, 6, 0], Head: [-24, 8, 10],
      LeftShoulder: [0, 8, 6], RightShoulder: [0, 20, -14],
      LeftArm: [40, -8, 16, -20], LeftForeArm: [-20, 0, 0, -30], LeftHand: [20, 0, 0],
      RightArm: [-138, 16, -8, 35], RightForeArm: [-34, 0, 0, 55], RightHand: [28, 0, 0],
      LeftUpLeg: [-122, 0, 6], LeftLeg: [112, 0, 0], LeftFoot: [-24, 0, 0],
      RightUpLeg: [-12, 0, -4], RightLeg: [52, 0, 0], RightFoot: [6, 0, 0] },
    hands: { L: [[4, 20, 24], 14, 15], R: [[-12, 44, 54], 28, 10] }
  };
  P.ChargePass = {
    label: 'Charge pass', hips: [54, 0, 0], air: 0.03,
    b: { Spine: [12, 0, 0], Spine1: [8, 0, 0], Spine2: [0, 0, 0], Neck: [-28, 0, 0], Head: [-26, 0, 4],
      LeftShoulder: [0, -6, 4], RightShoulder: [0, 10, -6],
      LeftArm: [-50, 0, 14, -30], LeftForeArm: [-30, 0, 0, -40], LeftHand: [10, 0, 0],
      RightArm: [-84, 0, -14, 30], RightForeArm: [-36, 0, 0, 40], RightHand: [10, 0, 0],
      LeftUpLeg: [-64, 0, 6], LeftLeg: [124, 0, 0], LeftFoot: [-10, 0, 0],
      RightUpLeg: [-74, 0, -6], RightLeg: [84, 0, 0], RightFoot: [-36, 0, 0] },
    hands: { L: [[6, 30, 36], 16, 15], R: [[0, 34, 44], 20, 12] }
  };
  P.Lunge = {
    label: 'Lunge — vồ trên không', hips: [70, 0, 0], air: 0.2, off: [0, 0, 0.06],
    b: { Spine: [6, 0, 0], Spine1: [-6, 0, 0], Spine2: [-14, 0, 0], Neck: [-36, 0, 0], Head: [-34, 0, 8],
      LeftShoulder: [0, -22, 26], RightShoulder: [0, 22, -26],
      LeftArm: [-162, -14, 30, -35], LeftForeArm: [-12, 0, 0, -55], LeftHand: [40, 0, 0],
      RightArm: [-154, 14, -34, 35], RightForeArm: [-20, 0, 0, 55], RightHand: [40, 0, 0],
      LeftUpLeg: [-52, 0, 14], LeftLeg: [96, 0, 0], LeftFoot: [34, 0, 0],
      RightUpLeg: [-14, 0, -10], RightLeg: [36, 0, 0], RightFoot: [40, 0, 0] },
    hands: { L: [[-18, 36, 46], 34, 5], R: [[-18, 36, 46], 34, 5] }
  };
  P.Snatch = {
    label: 'Snatch — chộp mặt', hips: [26, 16, 0],
    b: { Spine: [6, 10, 0], Spine1: [6, 10, 0], Spine2: [0, 8, 0], Neck: [-12, -12, 0], Head: [-22, -18, 74],
      LeftShoulder: [0, -24, 16], RightShoulder: [0, 24, -16],
      LeftArm: [-100, -12, 12, -32], LeftForeArm: [-10, -8, 0, -58], LeftHand: [22, 0, 0],
      RightArm: [-108, 12, -12, 32], RightForeArm: [-10, 8, 0, 58], RightHand: [22, 0, 0],
      LeftUpLeg: [-74, 0, 8], LeftLeg: [80, 0, 0], LeftFoot: [-32, 0, 0],
      RightUpLeg: [-8, 0, -8], RightLeg: [34, 0, 0], RightFoot: [-30, 0, 0] },
    hands: { L: [[20, 58, 68], 18, 30], R: [[6, 44, 54], 24, 15] }
  };
  // ---- kill-sequence poses ----
  P.Coil = {
    label: 'Coil — nén lực', hips: [42, 0, 0],
    b: { Spine: [12, 0, 0], Spine1: [10, 0, 0], Spine2: [4, 0, 0], Neck: [-34, 0, 0], Head: [-30, 10, -42],
      LeftShoulder: [0, 6, 18], RightShoulder: [0, -6, -18],
      LeftArm: [38, 0, 22, -20], LeftForeArm: [-70, 0, 0, -40], LeftHand: [40, 0, 0],
      RightArm: [38, 0, -22, 20], RightForeArm: [-70, 0, 0, 40], RightHand: [40, 0, 0],
      LeftUpLeg: [-112, 0, 22], LeftLeg: [136, 0, 0], LeftFoot: [-66, 0, 0],
      RightUpLeg: [-104, 0, -22], RightLeg: [130, 0, 0], RightFoot: [-68, 0, 0] },
    hands: { L: [[-20, 40, 50], 30, 10], R: [[-20, 40, 50], 30, 10] }
  };
  // Arms solved with a small IK pass so both wrists sit at the sides of the player's neck
  // (player 1.05 m away, neck 1.45 m, model scaled 2.4). Elbows stay outside the wrists -> no crossing.
  const neckArms = (ax, ay, az, fx, fy) => ({ LeftArm: [ax, ay, az, -32], LeftForeArm: [fx, fy, 0, -58], LeftHand: [18, 0, 0],
    RightArm: [ax, -ay, -az, 32], RightForeArm: [fx, -fy, 0, 58], RightHand: [18, 0, 0] });
  const stance = h => ({ LeftUpLeg: [-40 - h, 0, 12], LeftLeg: [70, 0, 0], LeftFoot: [-30, 0, 0], RightUpLeg: [6 - h, 0, -10], RightLeg: [36, 0, 0], RightFoot: [-40, 0, 0] });
  const CHOKE = { L: [[30, 72, 76], 8, 50], R: [[30, 72, 76], 8, 50] };
  P.NeckGrab = { label: 'NeckGrab — túm cổ', hips: [22, 0, 0], off: [0, 0, 0.12], hands: CHOKE,
    b: { Spine: [6, 0, 0], Spine1: [2, 0, 0], Spine2: [-6, 0, 0], Neck: [-28, 0, 0], Head: [-14, 0, 0],
      LeftShoulder: [0, -24, 18], RightShoulder: [0, 24, -18], ...neckArms(-85, 49, 12, -79, -72), ...stance(22) } };
  P.Lift = { label: 'Lift — nhấc bổng', hips: [8, 0, 0], off: [0, 0, 0.1], hands: CHOKE,
    b: { Spine: [0, 0, 0], Spine1: [-4, 0, 0], Spine2: [-6, 0, 0], Neck: [-12, 0, 0], Head: [-8, 0, 0],
      LeftShoulder: [0, -20, 30], RightShoulder: [0, 20, -30], ...neckArms(-76, 42, 12, -67, -53), ...stance(8) } };
  P.LiftTilt = { ...P.Lift, label: 'LiftTilt — nghiêng đầu 90°', b: { ...P.Lift.b, Neck: [-12, 0, -10], Head: [-8, 6, 90] } };
  // rears back but keeps the MOUTH aimed at the held player's face (head +Z = face direction)
  // Bite poses solved for MOUTH position + face direction (mouth = Head local (0,3.5,7), face = Head local (0,-0.3,1)).
  // The player's eye stays put; the head strikes upward-forward so the open mouth fills the player's view.
  P.BitePrep = { label: 'BitePrep — rút đầu, há miệng nhắm mặt', hips: [45, 0, 0], off: [0, 0, 0.03], hands: CHOKE,
    b: { Spine: [5, 0, 0], Spine1: [5, 0, 0], Spine2: [-19, 0, 0], Neck: [-14, 0, -8], Head: [-54, 0, -24],
      LeftShoulder: [0, -22, 26], RightShoulder: [0, 22, -26], ...neckArms(-115, 61, 36, -83, -36), ...stance(45) } };
  P.Bite = { label: 'Bite — đớp bằng miệng', hips: [45, 0, 0], off: [0, 0, 0.12], hands: CHOKE,
    b: { Spine: [1.5, 0, 0], Spine1: [1.5, 0, 0], Spine2: [-17, 0, 0], Neck: [-19, 0, -8], Head: [-52, 0, -24],
      LeftShoulder: [0, -22, 26], RightShoulder: [0, 22, -26], ...neckArms(-117, 87, 52, -116, -39), ...stance(45) } };
  P.BiteDown = { ...P.Bite, label: 'BiteDown — nghiến', b: { ...P.Bite.b, Neck: [P.Bite.b.Neck[0] + 8, 0, -12], Head: [P.Bite.b.Head[0] + 10, 0, -28] } };

  function mirrorPose(p) {
    const b = {};
    for (const k in p.b) {
      const nk = k.startsWith('Left') ? 'Right' + k.slice(4) : k.startsWith('Right') ? 'Left' + k.slice(5) : k;
      b[nk] = mir(p.b[k]);
    }
    return { ...p, hips: mir(p.hips), b, hands: { L: p.hands.R, R: p.hands.L } };
  }
  P.ChargeM = mirrorPose(P.Charge);
  P.ChargePassM = mirrorPose(P.ChargePass);

  // ---------- CLIPS ----------
  const ease = {
    lin: u => u,
    io: u => u * u * (3 - 2 * u),
    out: u => 1 - Math.pow(1 - u, 3),       // explosive start, soft settle
    in: u => u * u * u,
    snap: u => 1 - Math.pow(1 - u, 6)        // near-instant
  };
  // noise: (t, dur) -> {bone:[x,y,z]} extra character-space deltas
  const jitter = (t, f, a) => Math.sin(t * f) * 0.6 + Math.sin(t * f * 2.31 + 1.7) * 0.4;
  const CLIPS = [
    { name: 'WA_Pose_00_Weep', kind: 'pose', pose: 'Weep', band: 'Lần đầu thấy / rất xa',
      desc: 'Đứng gù, hai bàn tay úp kín mặt. Trạng thái "ngủ" kinh điển của Weeping Angel: người chơi tưởng là tượng.' },
    { name: 'WA_Pose_01_Lurk', kind: 'pose', pose: 'Lurk', band: 'Xa (> 12 m)',
      desc: 'Gù sâu, đầu gập ngang 62° như gãy cổ, hai tay dài thõng tới gối, vai phải nhô lệch. Báo hiệu: nó đã thức.' },
    { name: 'WA_Pose_02_Crawl', kind: 'pose', pose: 'Crawl', band: 'Xa–trung (8–12 m)',
      desc: 'Bò sát đất kiểu nhện, đầu gối bẻ ra ngoài, một tay nhấc móng lên giữa bước, đầu ngửa và nghiêng nhìn thẳng người chơi.' },
    { name: 'WA_Pose_03_Stalk', kind: 'pose', pose: 'Stalk', band: 'Trung (5–8 m)',
      desc: 'Ngồi thụp thủ thế: tay trái vươn thẳng về phía trước với móng xòe, tay phải giương sau vai sẵn sàng cào.' },
    { name: 'WA_Pose_04_Charge', kind: 'pose', pose: 'Charge', band: 'Gần (3–5 m)',
      desc: 'Bị "bắt quả tang" giữa cú lao: thân đổ ~60°, gối trái nâng cao, tay phải vươn cào tới, tay trái quăng ra sau.' },
    { name: 'WA_Pose_05_Lunge', kind: 'pose', pose: 'Lunge', band: 'Rất gần (1.5–3 m)',
      desc: 'Lơ lửng giữa cú vồ, thân gần nằm ngang, hai tay dang thẳng về phía camera, mười móng xòe tối đa, chân duỗi sau.' },
    { name: 'WA_Pose_06_Snatch', kind: 'pose', pose: 'Snatch', band: 'Sát mặt (< 1.5 m)',
      desc: 'Khung hình cuối trước khi chết: thân chồm vào, hai tay vươn ngang mặt người chơi như sắp kẹp đầu, móng trái quặp, đầu nghiêng 74°.' },
    { name: 'WA_Hunt_Loop', kind: 'loop', duration: 0.6, band: 'Chỉ khi KHÔNG bị nhìn',
      desc: 'Chu kỳ chạy săn 0.6 s: thân đổ thấp, tay cào xen kẽ, đầu giật liên tục. Mọi frame đều là một tư thế đáng sợ — nếu bị nhìn giữa chừng, đóng băng tại frame đó.',
      keys: [[0, 'Charge', 'io'], [0.15, 'ChargePass', 'io'], [0.3, 'ChargeM', 'io'], [0.45, 'ChargePassM', 'io'], [0.6, 'Charge', 'io']],
      noise: (t) => { const w = 2 * Math.PI / 0.6; return { Head: [6 * Math.sin(t * w * 3), 8 * Math.sin(t * w * 5 + 1), 10 * Math.sin(t * w * 4 + 2)], Neck: [0, 0, 5 * Math.sin(t * w * 2)] }; } },
    { name: 'WA_Kill_Snatch', kind: 'oneshot', duration: 3.2, band: 'Khoảng cách bắt (< 1 m)',
      desc: 'Jumpscare 3.2 s: vồ → hai tay túm cổ người chơi → nhấc bổng lên → đầu nó từ từ nghiêng 90° nhìn ngắm → giật về góc cũ → rút đầu, miệng há nhắm thẳng mặt → kéo đầu người chơi vào miệng, nghiến 2 lần, lắc như chó. Camera gắn vào tay nó từ 0.38 s.',
      events: [[0.1, 'coil'], [0.24, 'lunge'], [0.38, 'grab'], [0.5, 'lift'], [1.15, 'tilt'], [1.95, 'untilt'], [2.25, 'biteprep'], [2.4, 'bite'], [2.56, 'chomp'], [2.84, 'chomp']],
      keys: [[0, 'Stalk', 'io'], [0.1, 'Coil', 'out'], [0.24, 'Lunge', 'snap'], [0.38, 'NeckGrab', 'snap'], [0.5, 'NeckGrab', 'io'],
        [0.95, 'Lift', 'out'], [1.15, 'Lift', 'io'], [1.55, 'LiftTilt', 'io'], [1.95, 'LiftTilt', 'io'], [2.08, 'Lift', 'snap'],
        [2.25, 'BitePrep', 'io'], [2.4, 'Bite', 'snap'], [2.56, 'BiteDown', 'io'], [2.7, 'Bite', 'io'], [2.84, 'BiteDown', 'io'], [3.0, 'Bite', 'io'], [3.2, 'Bite', 'lin']],
      noise: (t) => {
        const hn = (k, sd) => { const x = Math.sin(k * 127.1 + sd * 311.7) * 43758.5453; return (x - Math.floor(x)) * 2 - 1; };
        const st = Math.floor(t * 15);                                   // sample-and-hold jerks (every 2 frames)
        const coil = t > 0.02 && t < 0.24 ? 1 : 0;
        const strain = t < 0.38 ? 0 : t < 2.25 ? 1 : 0;                  // arms trembling while holding the player up
        const tick = t > 1.15 && t < 1.95 ? 1 : 0;                       // tiny unnatural ticks while the head tilts
        const tear = t < 2.42 ? 0 : t < 3.0 ? 1 : Math.max(0, 1 - (t - 3.0) / 0.2);
        const shakeY = 18 * tear * Math.sin(t * 2 * Math.PI * 7), shakeZ = 12 * tear * Math.sin(t * 2 * Math.PI * 7 + 1.3);   // dog-like side shake, mouth stays on target
        const j = f => jitter(t, f);
        return {
          Head: [8 * coil * hn(st, 11) + 4 * tear * hn(st, 1) + 2.5 * tick * hn(st, 21), shakeY + 4 * tear * hn(st, 2) + 3 * tick * hn(st, 22), shakeZ],
          Neck: [3 * tear * hn(st, 4), 0.5 * shakeY, 0],
          Spine2: [6 * tear * j(17), 8 * tear * j(19), 6 * tear * j(29)],
          Spine1: [0, 5 * tear * j(23), 0],
          LeftArm: [2.5 * strain * j(41) + 6 * tear * j(23), 0, 2 * strain * j(53)], RightArm: [2.5 * strain * j(47) + 6 * tear * j(27), 0, 2 * strain * j(43)],
          LeftForeArm: [3 * strain * j(59) + 8 * tear * j(37), 0, 0], RightForeArm: [3 * strain * j(61) + 8 * tear * j(33), 0, 0],
          Hips: [4 * tear * j(13), 5 * tear * j(11), 0]
        };
      } }
  ];

  // ---------- BAKER ----------
  const FPS = 30;
  const GROUND_PTS = [['LeftToeBase', 0], ['LeftToe_End', 0], ['LeftFoot', 0.04], ['RightToeBase', 0], ['RightToe_End', 0], ['RightFoot', 0.04],
    ['LeftHand', 0.015], ['RightHand', 0.015], ['LeftHandMiddle4', 0.006], ['RightHandMiddle4', 0.006], ['LeftHandIndex4', 0.006], ['RightHandIndex4', 0.006],
    ['LeftLeg', 0.03], ['RightLeg', 0.03], ['Head', 0.06], ['Spine2', 0.07]];

  function expand(p) {
    const b = { ...p.b, Hips: p.hips }, loc = {};
    if (p.hands) {
      Object.assign(loc, hand('Left', ...p.hands.L), hand('Right', ...p.hands.R));
    }
    return { b, loc, air: p.air || 0, off: p.off || [0, 0, 0] };
  }

  function makeRig(nodes) {
    const idx = {}; nodes.forEach((n, i) => idx[n.name] = i);
    const hips = idx.Hips, arm = nodes[hips].parent;
    const base = nodes.map(n => ({ ...n }));
    base[hips].t = [0, -1.56, -54.55];              // standing height taken from the source mixamo clip
    const W = M.restWorld(base);
    const groundY = Math.min(...GROUND_PTS.slice(0, 6).map(([n, o]) => W[idx[n]].p[1] - o));
    return { nodes: base, idx, hips, arm, W, groundY };
  }

  function solve(rig, D, LOC, air, off) {
    const { nodes, idx, hips, arm, W } = rig, locals = {};
    for (const k in D) {
      const i = idx[k]; if (i == null) continue;
      const Wr = W[i].r;
      locals[i] = { r: M.qnorm(M.qmul(nodes[i].r, M.qmul(M.qconj(Wr), M.qmul(D[k], Wr)))) };
    }
    for (const k in LOC) { const i = idx[k]; if (i == null) continue; locals[i] = { r: M.qnorm(M.qmul(nodes[i].r, LOC[k])) }; }
    // ground lock
    const A = W[arm];
    const hp = W[hips].p;
    const setHipsWorld = p => { const l = M.qrot(M.qconj(A.r), [p[0] - A.p[0], p[1] - A.p[1], p[2] - A.p[2]]); return M.scl(l, 1 / A.s); };
    let wp = [hp[0] + off[0], hp[1], hp[2] + off[2]];
    (locals[hips] ||= {}).t = setHipsWorld(wp);
    const F = M.fk(nodes, locals);
    let minY = Infinity;
    GROUND_PTS.forEach(([n, o]) => { const y = F[idx[n]].p[1] - o; if (y < minY) minY = y; });
    wp[1] += rig.groundY + air - minY;
    locals[hips].t = setHipsWorld(wp);
    return locals;
  }

  function poseD(p) {
    const e = expand(p), D = {}, L = {};
    for (const k in e.b) D[k] = M.qdelta(e.b[k]);
    for (const k in e.loc) { const v = e.loc[k]; L[k] = M.qmul(M.qaxis([1, 0, 0], v[0]), M.qaxis([0, 0, 1], v[2])); }
    return { D, L, air: e.air, off: e.off };
  }
  const blendQ = (A, B, u) => { const o = {}, ks = new Set([...Object.keys(A), ...Object.keys(B)]); ks.forEach(k => o[k] = M.qslerp(A[k] || [0, 0, 0, 1], B[k] || [0, 0, 0, 1], u)); return o; };

  function sampleClip(rig, clip, t) {
    let pd;
    if (clip.kind === 'pose') pd = poseD(P[clip.pose]);
    else {
      const K = clip.keys; let i = 0;
      while (i < K.length - 2 && t > K[i + 1][0]) i++;
      const [t0, p0] = K[i], [t1, p1, e1] = K[i + 1];
      const u = Math.min(1, Math.max(0, (t - t0) / ((t1 - t0) || 1)));
      const a = poseD(P[p0]), b = poseD(P[p1]), w = ease[e1 || 'io'](u);
      pd = { D: blendQ(a.D, b.D, w), L: blendQ(a.L, b.L, w), air: a.air + (b.air - a.air) * w, off: a.off.map((v, j) => v + (b.off[j] - v) * w) };
      if (clip.noise) { const n = clip.noise(t); for (const k in n) pd.D[k] = M.qmul(pd.D[k] || [0, 0, 0, 1], M.qdelta(n[k])); }
    }
    return solve(rig, pd.D, pd.L, pd.air, pd.off);
  }

  // Bake every clip at FPS -> { name, duration, loop, times[], tracks: {nodeIndex: {r:[[x,y,z,w]...], t?:[[x,y,z]...]}} }
  function bake(nodes) {
    const rig = makeRig(nodes);
    const animated = Object.keys(rig.idx).filter(n => n !== 'Armature' && !n.startsWith('Mesh') && !/_End$|4$/.test(n)).map(n => rig.idx[n]);
    return { rig, clips: CLIPS.map(c => {
      const dur = c.kind === 'pose' ? 1 / FPS : c.duration;
      const n = c.kind === 'pose' ? 2 : Math.round(dur * FPS) + 1;
      const times = [], tracks = {};
      animated.forEach(i => tracks[i] = { r: [] }); tracks[rig.hips].t = [];
      for (let f = 0; f < n; f++) {
        const t = c.kind === 'pose' ? f / FPS : Math.min(dur, f / FPS);
        times.push(t);
        const L = sampleClip(rig, c, c.kind === 'pose' ? 0 : t);
        animated.forEach(i => tracks[i].r.push((L[i] && L[i].r) || rig.nodes[i].r));
        tracks[rig.hips].t.push(L[rig.hips].t);
      }
      // keep quaternion hemisphere continuous
      for (const i in tracks) { const r = tracks[i].r; for (let f = 1; f < r.length; f++) { const a = r[f - 1], b = r[f]; if (a[0]*b[0]+a[1]*b[1]+a[2]*b[2]+a[3]*b[3] < 0) r[f] = b.map(v => -v); } }
      return { name: c.name, kind: c.kind, loop: c.kind === 'loop', duration: dur, times, tracks, desc: c.desc, band: c.band, events: c.events || [] };
    }) };
  }

  G.SnatcherAnim = { POSES: P, CLIPS, FPS, bake, sampleClip, makeRig };
})(typeof window !== 'undefined' ? window : globalThis);

// Movement-only override. Keep the original poses and kill; replace only the hunt loop.
(function (G) {
  if (typeof require !== 'undefined') require('./snatcher_run.js');
  const original = G.SnatcherAnim, sprint = G.SnatcherRun, M = G.RigMath;
  if (!sprint) throw new Error('Load snatcher_run.js before the movement-only animation set.');
  const clips = original.CLIPS.map(c => c.name === 'WA_Hunt_Loop' ? sprint.CLIPS[0] : c);
  G.SnatcherAnim = { ...original, CLIPS: clips, RUN: sprint.RUN,
    sampleClip: (rig, clip, t) => clip.name === 'WA_Hunt_Loop' ? sprint.sampleClip(rig, sprint.CLIPS[0], t) : original.sampleClip(rig, clip, t),
    bake: nodes => {
      const baked = original.bake(nodes), running = sprint.bake(nodes).clips[0], rig = baked.rig;
      const watch = ['LeftToeBase', 'RightToeBase', 'LeftToe_End', 'RightToe_End', 'LeftFoot', 'RightFoot', 'Head', 'LeftHand', 'RightHand', 'Hips'];
      baked.clips = baked.clips.map(c => {
        if (c.name === 'WA_Hunt_Loop') return running;
        c.points = Object.fromEntries([...watch, 'Mouth'].map(k => [k, []]));
        const clip = original.CLIPS.find(k => k.name === c.name);
        for (const t of c.times) {
          const F = M.fk(rig.nodes, original.sampleClip(rig, clip, t));
          watch.forEach(k => c.points[k].push(F[rig.idx[k]].p));
          const H = F[rig.idx.Head];
          c.points.Mouth.push(M.add(H.p, M.scl(M.qrot(H.r, [0, 3.5, 7]), H.s)));
        }
        return c;
      });
      return baked;
    }
  };
})(typeof window !== 'undefined' ? window : globalThis);
