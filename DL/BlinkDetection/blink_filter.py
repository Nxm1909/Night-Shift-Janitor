"""Temporal filter: per-frame P(closed) -> stable eye state, blink events and long closures."""
import numpy as np


class BlinkFilter:
    """Exponential smoothing + hysteresis + per-player adaptation.

    closed  when smoothed p rises above the close threshold, open again when it falls below the open threshold.
    A closure lasting min_blink..max_blink seconds counts as a blink; longer is a held closure.

    Adaptive baseline: while the eyes are open the filter slowly learns this player's typical open-eye p.
    Narrow / monolid eyes or glasses can give a higher open-eye p; the thresholds are then raised relative to
    that baseline so the player is not reported as "closed" all the time.
    Unreliable frames (head turned or tilted too far, see pipeline.py) can never start a closure.
    """

    def __init__(self, close_th=0.6, open_th=0.4, alpha=0.6, min_blink=0.05, max_blink=0.4,
                 adaptive=True, close_margin=0.3, open_margin=0.15, baseline_rate=0.02, max_baseline=0.5):
        self.close_th, self.open_th = close_th, open_th
        self.alpha, self.min_blink, self.max_blink = alpha, min_blink, max_blink
        self.adaptive, self.close_margin, self.open_margin = adaptive, close_margin, open_margin
        self.baseline_rate, self.max_baseline = baseline_rate, max_baseline
        self.baseline = None
        self.blinks = 0
        self.long_closures = 0
        self.reset()

    def reset(self):
        self.smoothed = None
        self.closed = False
        self.closed_since = 0.0
        self.last_t = 0.0

    def set_thresholds(self, close_th, open_th):
        self.close_th, self.open_th = float(close_th), float(open_th)

    @property
    def effective_close(self):
        if not self.adaptive or self.baseline is None:
            return self.close_th
        return float(min(0.95, max(self.close_th, self.baseline + self.close_margin)))

    @property
    def effective_open(self):
        if not self.adaptive or self.baseline is None:
            return self.open_th
        return float(min(self.effective_close - 0.1, max(self.open_th, self.baseline + self.open_margin)))

    def update(self, p, t, reliable=True):
        """Feed one frame. Returns 'blink', 'long_close' or None."""
        self.last_t = t
        if not reliable:
            # Head pose too extreme: never start a closure; an ongoing one may still end.
            if self.closed and p <= self.effective_open:
                return self._open(t)
            return None
        self.smoothed = p if self.smoothed is None else self.alpha * p + (1 - self.alpha) * self.smoothed
        if not self.closed:
            if self.smoothed >= self.effective_close:
                self.closed, self.closed_since = True, t
            elif self.adaptive:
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
