using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;

/// <summary>
/// Player's real eye state for the Snatcher (Weeping Angel) mechanic.
/// Source 1: the deep learning blink detector (DL/BlinkDetection/blink_bridge.py) sending JSON over UDP on localhost.
/// Source 2: a held fallback key (B) so the mechanic can be played and tested without a webcam.
/// Created automatically when Play starts; no scene setup needed.
/// </summary>
public sealed class PlayerBlinkInput : MonoBehaviour
{
    public const int Port = 5065;
    const double StaleSeconds = 1.0;
    const Key FallbackKey = Key.B;
    const Key OverlayToggleKey = Key.F9;

    static PlayerBlinkInput _instance;

    /// <summary>True while the player's eyes are closed (webcam) or the fallback key is held.</summary>
    public static bool EyesClosed => _instance != null && _instance._eyesClosed;
    /// <summary>True while the webcam model sees the eyes closed (the fallback key is not included).</summary>
    public static bool WebcamEyesClosed => _instance != null && _instance._webcamClosed;
    /// <summary>True while packets from the blink bridge are arriving.</summary>
    public static bool WebcamConnected => _instance != null && _instance._connected;
    public static bool FaceVisible => _instance != null && _instance._connected && _instance._face;
    public static float ClosedProbability => _instance != null && _instance._connected ? _instance._probability : 0f;
    public static int BlinkCount => _instance != null ? _instance._blinks : 0;

    // Statistics for the Adafruit IO dashboard (AdafruitLightBridge publishes them during a shift).
    /// <summary>"OK", "NO FACE", "STARTING" or "OFF".</summary>
    public static string CameraStatus => _instance == null ? "OFF" : _instance.Status;
    /// <summary>Blinks per minute over the last 60 s of webcam data.</summary>
    public static float BlinkRatePerMinute => _instance != null ? _instance.BlinkRate() : 0f;
    /// <summary>PERCLOS: percentage of time the eyes were closed over the last 60 s with a visible face.</summary>
    public static float PerclosPercent => _instance != null ? _instance.Perclos() : 0f;
    /// <summary>Blinks since the statistics were last reset (start of the shift).</summary>
    public static int SessionBlinkCount => _instance != null ? _instance._sessionBlinks : 0;
    /// <summary>Closures longer than a blink (eyes held shut) since the last reset.</summary>
    public static int SessionLongClosures => _instance != null ? _instance._sessionLongClosures : 0;

    /// <summary>Start a new statistics period (called when a shift starts).</summary>
    public static void ResetSessionStatistics()
    {
        if (_instance == null) return;
        _instance._sessionBlinks = _instance._sessionLongClosures = 0;
        _instance._blinkTimes.Clear();
        Array.Clear(_instance._closedSeconds, 0, WindowSeconds);
        Array.Clear(_instance._faceSeconds, 0, WindowSeconds);
        _instance._statsStartTime = Time.unscaledTime;
    }

#pragma warning disable 0649 // fields are filled by JsonUtility
    [Serializable]
    class Packet
    {
        public long seq;
        public double t;
        public string backend;
        public bool face;
        public bool closed;
        public bool held;
        public bool pose_ok;
        public float p;
        public int blinks;
        public int long_closures;
    }
#pragma warning restore 0649

    const int WindowSeconds = 60;
    readonly System.Collections.Generic.Queue<float> _blinkTimes = new System.Collections.Generic.Queue<float>();
    readonly float[] _closedSeconds = new float[WindowSeconds];   // per-second buckets (ring buffer)
    readonly float[] _faceSeconds = new float[WindowSeconds];
    int _bucketSecond = -1;
    int _sessionBlinks, _sessionLongClosures;
    int _lastPacketBlinks = -1, _lastPacketLongClosures = -1;
    float _statsStartTime;

    string Status => _connected ? (_face ? "OK" : "NO FACE") : BlinkBridgeLauncher.IsRunning ? "STARTING" : "OFF";

    float BlinkRate()
    {
        float now = Time.unscaledTime;
        while (_blinkTimes.Count > 0 && now - _blinkTimes.Peek() > WindowSeconds) _blinkTimes.Dequeue();
        float window = Mathf.Clamp(now - _statsStartTime, 10f, WindowSeconds);   // short sessions: scale up
        return _blinkTimes.Count * 60f / window;
    }

    float Perclos()
    {
        float closed = 0f, face = 0f;
        for (int i = 0; i < WindowSeconds; i++) { closed += _closedSeconds[i]; face += _faceSeconds[i]; }
        return face > 1f ? 100f * closed / face : 0f;
    }

    void UpdateStatistics(Packet packet)
    {
        float now = Time.unscaledTime;
        int second = Mathf.FloorToInt(now);
        if (second != _bucketSecond)
        {
            // clear the buckets of the seconds that passed since the last frame
            int steps = _bucketSecond < 0 ? WindowSeconds : Mathf.Min(WindowSeconds, second - _bucketSecond);
            for (int s = 1; s <= steps; s++)
            {
                int i = ((second - steps + s) % WindowSeconds + WindowSeconds) % WindowSeconds;
                _closedSeconds[i] = _faceSeconds[i] = 0f;
            }
            _bucketSecond = second;
        }
        int bucket = second % WindowSeconds;
        if (_face)
        {
            _faceSeconds[bucket] += Time.unscaledDeltaTime;
            if (packet.closed) _closedSeconds[bucket] += Time.unscaledDeltaTime;
        }

        if (packet == null) return;
        // The bridge counts since it started; a smaller value means it restarted.
        int newBlinks = _lastPacketBlinks < 0 ? 0 : packet.blinks >= _lastPacketBlinks ? packet.blinks - _lastPacketBlinks : packet.blinks;
        int newLong = _lastPacketLongClosures < 0 ? 0 : packet.long_closures >= _lastPacketLongClosures
            ? packet.long_closures - _lastPacketLongClosures : packet.long_closures;
        _lastPacketBlinks = packet.blinks;
        _lastPacketLongClosures = packet.long_closures;
        for (int i = 0; i < newBlinks; i++) _blinkTimes.Enqueue(now);
        _sessionBlinks += newBlinks;
        _sessionLongClosures += newLong;
    }

    readonly object _lock = new object();
    UdpClient _udp;
    Thread _thread;
    volatile bool _running;

    // Written by the receive thread under _lock.
    Packet _latest;
    long _latestTimestamp;

    // Main-thread state.
    bool _eyesClosed, _webcamClosed, _connected, _face;
    float _probability;
    int _blinks;
    string _backend = "";
    bool _showOverlay;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (_instance != null) return;
        var go = new GameObject(nameof(PlayerBlinkInput));
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<PlayerBlinkInput>();
    }

    void Awake()
    {
        _showOverlay = Application.isEditor || Debug.isDebugBuild;
        _statsStartTime = Time.unscaledTime;
    }

    void OnEnable()
    {
        try
        {
            _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, Port));
            _udp.Client.ReceiveTimeout = 500;
        }
        catch (SocketException e)
        {
            Debug.LogWarning($"[Blink] Cannot listen on UDP {Port} ({e.Message}). Webcam blinks disabled; hold {FallbackKey} to close eyes.", this);
            _udp = null;
            return;
        }
        _running = true;
        _thread = new Thread(ReceiveLoop) { IsBackground = true, Name = "PlayerBlinkInput UDP" };
        _thread.Start();
        NightShiftJanitor.Gameplay.GameplayOptions.Changed += OnGameplayOptionsChanged;
        BlinkBridgeLauncher.Start();   // listener first, so the detector's first packets are not lost
    }

    /// <summary>Settings > Controls > webcam eye detection: start or stop the detector right away.</summary>
    void OnGameplayOptionsChanged()
    {
        if (!NightShiftJanitor.Gameplay.GameplayOptions.WebcamBlinkEnabled) BlinkBridgeLauncher.Stop();
        else if (_running) BlinkBridgeLauncher.Start();
    }

    void ReceiveLoop()
    {
        var remote = new IPEndPoint(IPAddress.Any, 0);
        while (_running)
        {
            try
            {
                byte[] data = _udp.Receive(ref remote);
                var packet = JsonUtility.FromJson<Packet>(Encoding.UTF8.GetString(data));
                if (packet == null) continue;
                lock (_lock)
                {
                    _latest = packet;
                    _latestTimestamp = Stopwatch.GetTimestamp();
                }
            }
            catch (SocketException) { }               // receive timeout; loop to check _running
            catch (ObjectDisposedException) { break; }  // socket closed on shutdown
            catch (ArgumentException) { }              // malformed JSON
        }
    }

    void Update()
    {
        Packet packet;
        long timestamp;
        lock (_lock)
        {
            packet = _latest;
            timestamp = _latestTimestamp;
        }

        double age = packet == null ? double.MaxValue : (Stopwatch.GetTimestamp() - timestamp) / (double)Stopwatch.Frequency;
        // Turned off in Settings: ignore late packets so only the B key closes the eyes.
        _connected = age < StaleSeconds && NightShiftJanitor.Gameplay.GameplayOptions.WebcamBlinkEnabled;
        _face = _connected && packet.face;
        _probability = _connected ? packet.p : 0f;
        if (packet != null) { _blinks = packet.blinks; _backend = packet.backend; }

        UpdateStatistics(_connected ? packet : null);

        var keyboard = Keyboard.current;
        bool keyHeld = keyboard != null && keyboard[FallbackKey].isPressed;
        _webcamClosed = _face && packet.closed;
        _eyesClosed = keyHeld || _webcamClosed;

        if (keyboard != null && keyboard[OverlayToggleKey].wasPressedThisFrame) _showOverlay = !_showOverlay;
    }

    void OnGUI()
    {
        if (!_showOverlay) return;
        string text = $"BLINK CAM: {Status}   {(_eyesClosed ? "EYES CLOSED" : "eyes open")}   p={_probability:0.00}   " +
                      $"blinks={_sessionBlinks}   rate={BlinkRate():0}/min   PERCLOS={Perclos():0.0}%"
                      + (_connected ? $"   [{_backend}]" : $"   (hold {FallbackKey})") + "   F9 hide";
        var rect = new Rect(10, Screen.height - 30, 820, 22);
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
        GUI.color = _eyesClosed ? new Color(1f, 0.45f, 0.35f) : Color.white;
        GUI.Label(new Rect(rect.x + 6, rect.y + 2, rect.width, rect.height), text);
        GUI.color = Color.white;
    }

    void Shutdown()
    {
        NightShiftJanitor.Gameplay.GameplayOptions.Changed -= OnGameplayOptionsChanged;
        BlinkBridgeLauncher.Stop();
        _running = false;
        _udp?.Close();
        _udp = null;
        if (_thread != null && _thread.IsAlive) _thread.Join(600);
        _thread = null;
    }

    void OnDisable() => Shutdown();
    void OnApplicationQuit() => Shutdown();

    void OnDestroy()
    {
        Shutdown();
        if (_instance == this) _instance = null;
    }
}
