-- Created on the first start of the db container (empty volume).

CREATE TABLE IF NOT EXISTS sessions (
    sid         TEXT PRIMARY KEY,           -- shift session id, also carried by the QR code (s=)
    day         INT,
    started_at  TIMESTAMPTZ NOT NULL DEFAULT now(),
    ended_at    TIMESTAMPTZ,
    last_seen   TIMESTAMPTZ NOT NULL DEFAULT now(),
    hidden      INT NOT NULL DEFAULT 0      -- trash spots already gone (last state published by the PC)
);

CREATE TABLE IF NOT EXISTS events (
    id       BIGSERIAL PRIMARY KEY,
    sid      TEXT NOT NULL REFERENCES sessions(sid) ON DELETE CASCADE,
    kind     TEXT NOT NULL,                 -- start | end | clean (phone) | pickup (PC) | phone-online | phone-offline
    area     TEXT,
    trash    TEXT,
    via      TEXT,                          -- gesture | button (phone cleans)
    device   TEXT,
    payload  JSONB NOT NULL DEFAULT '{}'::jsonb,
    at       TIMESTAMPTZ NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS events_sid_at ON events (sid, at);
CREATE INDEX IF NOT EXISTS events_kind ON events (kind);
