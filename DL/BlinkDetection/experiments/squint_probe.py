"""How do the deployed and the old model score narrowed-but-open eyes? No webcam: RT-BENE frames + CEW faces."""
import sys; sys.path.insert(0, ".")
import numpy as np, onnxruntime as ort, cv2, json
from pathlib import Path
from common import RTBENE_SEQ
from data import load_processed, split_indices

def sess(p):
    s = ort.InferenceSession(str(p), providers=["CPUExecutionProvider"])
    return lambda x: np.concatenate([s.run(["p_closed"], {"eyes": x[i:i+512, None].astype(np.float32)/255})[0] for i in range(0, len(x), 512)])
models = {"s5 (deployed, th .38)": (sess("models/blink_cnn.onnx"), 0.38),
          "effnet_ft (old)": (sess("runs/effnet_ft/model.onnx"), json.load(open("runs/effnet_ft/model.json"))["threshold"])}
z = np.load(RTBENE_SEQ)
sel = np.isin(z["split"], ["val", "test"])
imgs, lab = z["images"][sel].reshape(-1, 96, 96), np.repeat(z["label"][sel], 2)
print("RT-BENE val+test, both eyes; close threshold of the live filter = th+0.1")
for name, (f, th) in models.items():
    p = f(imgs)
    for v, desc in ((0.0, "open"), (0.5, "half/disputed"), (1.0, "closed")):
        q = p[lab == v]
        print(f"  {name:22s} {desc:14s} n={len(q):6d} mean p {q.mean():.2f}  >close({th+.1:.2f}) {100*(q>th+.1).mean():5.1f}%")
images, meta = load_processed()
idx = split_indices(meta, "test", dataset="cew")
y = meta["label_closed"].to_numpy()[idx]
for name, (f, th) in models.items():
    p = f(images[idx])
    o = p[y == 0]
    print(f"CEW test open eyes {name:22s} n={len(o)} >close {100*(o>th+.1).mean():.1f}%  p>0.2 {100*(o>0.2).mean():.1f}%")
    if "s5" in name:
        top = idx[y == 0][np.argsort(-o)[:24]]
        tiles = [cv2.putText(cv2.cvtColor(cv2.resize(images[i], (128, 128)), cv2.COLOR_GRAY2BGR), f"{p[list(idx).index(i)]:.2f}", (3, 14), 0, 0.45, (0,0,255), 1) for i in top]
        grid = np.vstack([np.hstack(tiles[r*8:(r+1)*8]) for r in range(3)])
        cv2.imwrite(sys.argv[1], grid)
