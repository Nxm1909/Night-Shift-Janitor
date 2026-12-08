"""Webcam frames for Unity's wall-sigil hand panel (WebcamHandTracker.cs), through named shared memory.

Unity cannot read the OBS Virtual Camera through WebCamTexture (black frames), so this process owns the camera and
copies frames while Unity asks for them (it refreshes `requestMs` every frame). The hand models (BlazeHand + the
gesture MLP from this folder) run inside Unity; this script only captures.
Started and stopped by CameraBridgeLauncher.cs when the panel opens and closes.

Layout (little endian): 0 int32 version | 8 int64 requestMs | 16 int64 seq (odd while writing) |
24 int32 width | 28 int32 height | 32 int32 channels | 64.. RGB24 rows bottom-up (Texture2D layout).

Examples:
  python camera_bridge.py              camera 0, no window
  python camera_bridge.py --preview    with a small preview window
"""
import argparse
import mmap
import time

import cv2


class HandFrameShare:
    NAME = "NSJ_HandFrames"
    HEADER = 64
    CAPACITY = HEADER + 1280 * 720 * 3

    def __init__(self):
        self.mem = mmap.mmap(-1, self.CAPACITY, tagname=self.NAME)
        self.mem[0:4] = (1).to_bytes(4, "little")
        self.seq = 0

    def request_age_ms(self):
        request = int.from_bytes(self.mem[8:16], "little", signed=True)
        return time.time() * 1000 - request

    def wanted(self):
        return 0 <= self.request_age_ms() < 1000

    def publish(self, frame):
        height, width = frame.shape[:2]
        size = width * height * 3
        if self.HEADER + size > self.CAPACITY:
            return
        rgb = frame[::-1, :, ::-1].tobytes()   # BGR top-down -> RGB bottom-up
        self.seq += 1                          # odd: writing
        self.mem[16:24] = self.seq.to_bytes(8, "little")
        self.mem[24:36] = width.to_bytes(4, "little") + height.to_bytes(4, "little") + (3).to_bytes(4, "little")
        self.mem[self.HEADER:self.HEADER + size] = rgb
        self.seq += 1                          # even: complete
        self.mem[16:24] = self.seq.to_bytes(8, "little")

    def close(self):
        self.mem.close()


def open_camera(index=0, width=640, height=480, fps=30):
    cap = cv2.VideoCapture(index, cv2.CAP_DSHOW)
    cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*"MJPG"))
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, width)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, height)
    cap.set(cv2.CAP_PROP_FPS, fps)
    cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)
    if not cap.isOpened():
        raise SystemExit(f"Cannot open camera {index}. Is another program (Zalo, browser, OBS) using it?")
    ok, _ = cap.read()
    if not ok:
        raise SystemExit(f"Camera {index} opened but returned no frame.")
    return cap


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--camera", type=int, default=0)
    ap.add_argument("--preview", action="store_true")
    ap.add_argument("--idle-exit", type=float, default=30, metavar="SECONDS",
                    help="quit when Unity has not asked for a frame for this long (Unity stopped without killing us)")
    args = ap.parse_args()

    share = HandFrameShare()
    cap = open_camera(args.camera)
    height, width = cap.read()[1].shape[:2]
    print(f"Camera bridge -> shared memory {HandFrameShare.NAME} | camera {args.camera} {width}x{height}", flush=True)

    last_wanted = time.monotonic()
    try:
        while True:
            ok, frame = cap.read()
            if not ok:
                print("Camera frame lost.", flush=True)
                break
            if share.wanted():
                share.publish(frame)
                last_wanted = time.monotonic()
            elif time.monotonic() - last_wanted > args.idle_exit:
                break
            if args.preview:
                cv2.imshow("Camera bridge", cv2.flip(frame, 1))
                if cv2.waitKey(1) & 0xFF in (ord("q"), 27):
                    break
    except KeyboardInterrupt:
        pass
    finally:
        share.close()
        cap.release()
        cv2.destroyAllWindows()


if __name__ == "__main__":
    main()
