"""Night Shift Janitor sync API.

Subscribes to every shift on the MQTT broker (topics nsj/s/<sid>/...), stores sessions and events in Postgres,
and serves a small REST API plus the dashboard (static/index.html).

Topics (JSON payloads, see docs/ar-minigame.md):
  nsj/s/<sid>/pc              PC game events     {"type": "start", "day": 3} | {"type": "end"} | {"type": "pickup", "area", "trash"}
  nsj/s/<sid>/state           retained, PC       {"day": 3, "open": true, "hidden": ["<trash id>", ...]}
  nsj/s/<sid>/clean           phone              {"area", "trash", "via": "gesture"|"button", "device"}
  nsj/s/<sid>/done            phone              {"area", "cleaned", "seconds", "gesture", "button", "device"}
  nsj/s/<sid>/reward          PC                 {"area", "amount", "granted", "device"}   (one paid reward per day)
  nsj/s/<sid>/phone/<device>  retained, phone    {"online": true, "area"}   (last will: {"online": false})
"""

import json
import logging
import os
import threading
import time
from contextlib import asynccontextmanager
from pathlib import Path

import paho.mqtt.client as mqtt
from fastapi import FastAPI, HTTPException
from fastapi.responses import FileResponse
from psycopg.rows import dict_row
from psycopg.types.json import Jsonb
from psycopg_pool import ConnectionPool

log = logging.getLogger("nsj")
logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(message)s")

MQTT_HOST = os.environ.get("MQTT_HOST", "localhost")
MQTT_PORT = int(os.environ.get("MQTT_PORT", "1883"))
DATABASE_URL = os.environ.get("DATABASE_URL", "postgresql://nsj:nsj@localhost:5432/nsj")
TOPIC_ROOT = "nsj/s/"
STATIC = Path(__file__).parent / "static"

pool = ConnectionPool(DATABASE_URL, min_size=1, max_size=5, open=False, kwargs={"autocommit": True})
mqtt_connected = threading.Event()


# ── storing broker messages ──────────────────────────────────────────────────

def parse_topic(topic: str):
    """'nsj/s/<sid>/<channel>[/<device>]' -> (sid, channel, device) or None."""
    if not topic.startswith(TOPIC_ROOT):
        return None
    parts = topic[len(TOPIC_ROOT):].split("/")
    if len(parts) < 2 or not parts[0]:
        return None
    return parts[0], parts[1], (parts[2] if len(parts) > 2 else None)


def event_from_message(channel: str, device: str | None, data: dict):
    """Maps a message to (kind, area, trash, via, device) for the events table, or None (state)."""
    if channel == "pc":
        kind = str(data.get("type", ""))
        if kind not in ("start", "end", "pickup"):
            return None
        return kind, data.get("area"), data.get("trash"), None, None
    if channel == "clean":
        return "clean", data.get("area"), data.get("trash"), data.get("via"), data.get("device") or device
    if channel == "done":
        return "done", data.get("area"), None, None, data.get("device")
    if channel == "reward":
        return ("reward" if data.get("granted") else "reward-refused"), data.get("area"), None, None, data.get("device")
    if channel == "phone" and device:
        return ("phone-online" if data.get("online") else "phone-offline"), data.get("area"), None, None, device
    return None


def store(topic: str, payload: bytes, retained: bool):
    parsed = parse_topic(topic)
    if parsed is None:
        return
    sid, channel, device = parsed
    # Empty payloads clear retained messages; test-* sessions come from the Unity EditMode tests.
    if not payload or sid.startswith("test-"):
        return
    try:
        data = json.loads(payload.decode("utf-8")) if payload else {}
        if not isinstance(data, dict):
            return
    except (UnicodeDecodeError, json.JSONDecodeError):
        log.warning("ignored non-JSON message on %s", topic)
        return

    with pool.connection() as conn:
        day = data.get("day") if isinstance(data.get("day"), int) and data["day"] > 0 else None
        conn.execute(
            """INSERT INTO sessions (sid, day) VALUES (%s, %s)
               ON CONFLICT (sid) DO UPDATE SET last_seen = now(), day = COALESCE(EXCLUDED.day, sessions.day)""",
            (sid, day),
        )
        if channel == "state":
            hidden = data.get("hidden") if isinstance(data.get("hidden"), list) else []
            conn.execute("UPDATE sessions SET hidden = %s WHERE sid = %s", (len(hidden), sid))
            if data.get("open") is False:
                conn.execute("UPDATE sessions SET ended_at = COALESCE(ended_at, now()) WHERE sid = %s", (sid,))
            return
        # Retained messages are replayed every time we (re)subscribe: they were stored when they first arrived.
        if retained:
            return
        event = event_from_message(channel, device, data)
        if event is None:
            return
        kind, area, trash, via, dev = event
        conn.execute(
            "INSERT INTO events (sid, kind, area, trash, via, device, payload) VALUES (%s, %s, %s, %s, %s, %s, %s)",
            (sid, kind, area, trash, via, dev, Jsonb(data)),
        )
        if kind == "start":
            conn.execute("UPDATE sessions SET started_at = now(), ended_at = NULL WHERE sid = %s", (sid,))
        elif kind == "end":
            conn.execute("UPDATE sessions SET ended_at = now() WHERE sid = %s", (sid,))
    log.info("%s %s %s", sid, channel, data)


def on_connect(client, userdata, flags, reason_code, properties):
    if reason_code.is_failure:
        log.warning("MQTT connect failed: %s", reason_code)
        return
    client.subscribe(TOPIC_ROOT + "#", qos=1)
    mqtt_connected.set()
    log.info("MQTT connected to %s:%s", MQTT_HOST, MQTT_PORT)


def on_disconnect(client, userdata, flags, reason_code, properties):
    mqtt_connected.clear()
    log.warning("MQTT disconnected: %s", reason_code)


def on_message(client, userdata, msg):
    try:
        store(msg.topic, msg.payload, msg.retain)
    except Exception:  # keep the network loop alive whatever happens in the database
        log.exception("failed to store %s", msg.topic)


def start_mqtt() -> mqtt.Client:
    client = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2, client_id=f"nsj-api-{os.getpid()}")
    client.on_connect = on_connect
    client.on_disconnect = on_disconnect
    client.on_message = on_message
    client.reconnect_delay_set(1, 10)
    while True:
        try:
            client.connect(MQTT_HOST, MQTT_PORT, keepalive=30)
            break
        except OSError as error:
            log.warning("MQTT broker not reachable yet (%s), retrying", error)
            time.sleep(2)
    client.loop_start()
    return client


@asynccontextmanager
async def lifespan(_: FastAPI):
    pool.open(wait=True, timeout=60)
    client = start_mqtt()
    yield
    client.loop_stop()
    client.disconnect()
    pool.close()


app = FastAPI(title="Night Shift Janitor sync API", lifespan=lifespan)


# ── REST API ─────────────────────────────────────────────────────────────────

def query(sql: str, params=()):
    with pool.connection() as conn, conn.cursor(row_factory=dict_row) as cur:
        cur.execute(sql, params)
        return cur.fetchall()


@app.get("/api/health")
def health():
    try:
        query("SELECT 1")
        db = True
    except Exception:
        db = False
    return {"db": db, "mqtt": mqtt_connected.is_set()}


SESSION_COLUMNS = """
    s.sid, s.day, s.started_at, s.ended_at, s.last_seen, s.hidden,
    COUNT(*) FILTER (WHERE e.kind = 'clean')  AS cleaned_ar,
    COUNT(*) FILTER (WHERE e.kind = 'pickup') AS picked_pc,
    COUNT(DISTINCT e.device) FILTER (WHERE e.kind = 'phone-online') AS phones
"""


@app.get("/api/sessions")
def sessions(limit: int = 20):
    return query(
        f"""SELECT {SESSION_COLUMNS} FROM sessions s LEFT JOIN events e ON e.sid = s.sid
            GROUP BY s.sid ORDER BY s.last_seen DESC LIMIT %s""",
        (max(1, min(limit, 200)),),
    )


@app.get("/api/sessions/{sid}")
def session(sid: str):
    rows = query(
        f"SELECT {SESSION_COLUMNS} FROM sessions s LEFT JOIN events e ON e.sid = s.sid WHERE s.sid = %s GROUP BY s.sid",
        (sid,),
    )
    if not rows:
        raise HTTPException(404, "unknown session")
    events = query(
        "SELECT kind, area, trash, via, device, at FROM events WHERE sid = %s ORDER BY at DESC LIMIT 200", (sid,)
    )
    return {**rows[0], "events": events}


@app.get("/api/events")
def events(limit: int = 30):
    return query(
        "SELECT sid, kind, area, trash, via, device, at FROM events ORDER BY at DESC LIMIT %s",
        (max(1, min(limit, 200)),),
    )


@app.get("/api/stats")
def stats():
    totals = query(
        """SELECT (SELECT COUNT(*) FROM sessions) AS sessions,
                  COUNT(*) FILTER (WHERE kind = 'clean')                      AS cleaned_ar,
                  COUNT(*) FILTER (WHERE kind = 'pickup')                     AS picked_pc,
                  COUNT(*) FILTER (WHERE kind = 'clean' AND via = 'gesture')  AS gesture,
                  COUNT(*) FILTER (WHERE kind = 'clean' AND via = 'button')   AS button,
                  COUNT(DISTINCT device) FILTER (WHERE kind = 'phone-online') AS phones,
                  COUNT(*) FILTER (WHERE kind = 'done')                       AS minigames,
                  COALESCE(SUM((payload->>'amount')::bigint) FILTER (WHERE kind = 'reward'), 0) AS rewarded
           FROM events"""
    )[0]
    areas = query(
        """SELECT area,
                  COUNT(*) FILTER (WHERE kind = 'clean')  AS ar,
                  COUNT(*) FILTER (WHERE kind = 'pickup') AS pc
           FROM events WHERE area IS NOT NULL AND kind IN ('clean', 'pickup')
           GROUP BY area ORDER BY COUNT(*) DESC"""
    )
    return {**totals, "areas": areas}


@app.get("/")
def dashboard():
    return FileResponse(STATIC / "index.html")
