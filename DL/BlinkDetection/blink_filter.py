"""Temporal filter: per-frame P(closed) -> stable eye state, blink events and long closures."""
import math

import numpy as np

# Smoothing time constant (seconds). 0.036 s reproduces the old per-frame alpha of 0.6 at 30 fps; because the
# smoothing now depends on the real time between frames, it behaves the same at 20, 25 or 30 fps.
DEFAULT_TAU = 0.036
REFERENCE_DT = 1 / 30

# Smile gate. A broad smile pushes the cheeks up and narrows the eyes to a slit that the eye-crop model (and EAR,
# and MediaPipe's own eyeBlink) mistake for closed eyes. While MediaPipe's mouthSmile score is high, a closure
# needs much stronger evidence: the close threshold is raised towards SMILE_CLOSE (fully at SMILE_FULL).
# The gate fades out over SMILE_RELEASE seconds so the eyes have time to reopen after the smile ends.
SMILE_START, SMILE_FULL = 0.35, 0.65
SMILE_CLOSE = 0.85
SMILE_RELEASE = 0.25


def smile_strength(smile):
    """mouthSmile score (0..1, NaN when unknown) -> 0 (no smile) .. 1 (broad smile)."""
    if smile is None or not math.isfinite(smile):
        return 0.0
    return float(np.clip((smile - SMILE_START) / (SMILE_FULL - SMILE_START), 0.0, 1.0))


class BlinkFilter:
    """Time-based exponential smoothing + hysteresis + per-player adaptation.

    smoothing  alpha = 1 - exp(-dt / tau), dt = seconds since the previous frame (tau = 0 disables smoothing).

    closed  when smoothed p rises above the close threshold, open again when it falls below the open threshold.
    A closure lasting min_blink..max_blink seconds counts as a blink; longer is a held closure.

    Adaptive baseline: while the eyes are open the filter slowly learns this player's typical open-eye p.
    Narrow / monolid eyes or glasses can give a higher open-eye p; the thresholds are then raised relative to
    that baseline so the player is not reported as "closed" all the time.
    Unreliable frames (head turned or tilted too far, see pipeline.py) can never start a closure.

    Smile gate: update(..., smile=mouthSmile) raises the close threshold while the player smiles (see SMILE_*),
    and the open-eye baseline is not learned from smiling frames.
    """

    def __init__(self, close_th=0.6, open_th=0.4, tau=DEFAULT_TAU, min_blink=0.05, max_blink=0.4,
                 adaptive=True, close_margin=0.3, open_margin=0.15, baseline_rate=0.02, max_baseline=0.5,
                 smile_gate=True):
        self.close_th, self.open_th = close_th, open_th
        self.tau, self.min_blink, self.max_blink = tau, min_blink, max_blink
        self.adaptive, self.close_margin, self.open_margin = adaptive, close_margin, open_margin
        self.baseline_rate, self.max_baseline = baseline_rate, max_baseline
        self.smile_gate = smile_gate
        self.baseline = None
        self.blinks = 0
        self.long_closures = 0
        self.reset()

    def reset(self):
        self.smoothed = None
        self.closed = False
        self.closed_since = 0.0
        self.last_t = 0.0
        self.prev_t = None
        self.smile_level = 0.0
        self.smile_t = None

    def _alpha(self, t):
        """Weight of the new frame: 1 - exp(-dt / tau). The first frame and tau <= 0 take the raw value."""
        if self.tau <= 0 or self.prev_t is None:
            return 1.0
        dt = t - self.prev_t
        if dt <= 0:
            dt = REFERENCE_DT
        return 1.0 - math.exp(-dt / self.tau)

    def set_thresholds(self, close_th, open_th):
        self.close_th, self.open_th = float(close_th), float(open_th)

    def _update_smile(self, smile, t):
        """Smile level follows a rising smile at once and fades with SMILE_RELEASE after it."""
        level = smile_strength(smile) if self.smile_gate else 0.0
        if self.smile_t is not None and t > self.smile_t:
            level = max(level, self.smile_level * math.exp(-(t - self.smile_t) / SMILE_RELEASE))
        self.smile_level, self.smile_t = level, t

    @property
    def effective_close(self):
        if not self.adaptive or self.baseline is None:
            close = self.close_th
        else:
            close = min(0.95, max(self.close_th, self.baseline + self.close_margin))
        if self.smile_level > 0:
            close += self.smile_level * max(0.0, SMILE_CLOSE - close)
        return float(close)

    @property
    def effective_open(self):
        if not self.adaptive or self.baseline is None:
            return self.open_th
        return float(min(self.effective_close - 0.1, max(self.open_th, self.baseline + self.open_margin)))

    def update(self, p, t, reliable=True, smile=None):
        """Feed one frame (smile = MediaPipe mouthSmile, optional). Returns 'blink', 'long_close' or None."""
        self.last_t = t
        self._update_smile(smile, t)
        if not reliable:
            # Head pose too extreme: never start a closure; an ongoing one may still end.
            if self.closed and p <= self.effective_open:
                return self._open(t)
            return None
        alpha = self._alpha(t)
        self.prev_t = t
        self.smoothed = p if self.smoothed is None else alpha * p + (1 - alpha) * self.smoothed
        if not self.closed:
            if self.smoothed >= self.effective_close:
                self.closed, self.closed_since = True, t
            elif self.adaptive and self.smile_level < 0.1:   # a smiling face is not the usual open-eye look
                target = min(self.smoothed, self.max_baseline)
                self.baseline = target if self.baseline is None else (1 - self.baseline_rate) * self.baseline + self.baseline_rate * target
        elif self.smoothed <= self.effective_open:
            return self._open(t)
        return None

    def _open(self, t):
        self.closed = False
        duration = t - self.closed_since
        if self.min_blink <= duration <= self.max_blink:
            self.blinks += 1
            return "blink"
        if duration > self.max_blink:
            self.long_closures += 1
            return "long_close"
        return None

    @property
    def held(self):
        return self.closed and self.last_t - self.closed_since > self.max_blink

    @property
    def state(self):
        if not self.closed:
            return "OPEN"
        return "HELD" if self.held else "CLOSED"


def thresholds_from_calibration(open_values, closed_values, min_gap=0.15):
    """Place the hysteresis band between the user's typical open and closed values."""
    open_values = np.asarray([v for v in open_values if np.isfinite(v)])
    closed_values = np.asarray([v for v in closed_values if np.isfinite(v)])
    if len(open_values) < 10 or len(closed_values) < 10:
        return None
    o, c = float(np.median(open_values)), float(np.median(closed_values))
    gap = c - o
    if gap < min_gap:
        return None
    return {"close": round(o + 0.6 * gap, 3), "open": round(o + 0.4 * gap, 3),
            "median_open": round(o, 3), "median_closed": round(c, 3)}
