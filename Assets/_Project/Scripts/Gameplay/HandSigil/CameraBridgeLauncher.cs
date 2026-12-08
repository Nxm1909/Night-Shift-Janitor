using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace NightShiftJanitor.Gameplay.HandSigil
{
    /// <summary>
    /// Starts the webcam bridge (DL/GestureRecognition/camera_bridge.py) while the hand-sigil panel is open and stops it
    /// when the panel closes, so the camera is only on while the player draws. The bridge only copies camera frames into
    /// the shared memory <see cref="WebcamHandTracker"/> reads; the hand models run in Unity.
    /// The venv python.exe on Windows is a launcher that spawns the real interpreter as a child process, so the whole
    /// process tree is killed on stop (otherwise the orphaned interpreter would keep the webcam busy).
    /// </summary>
    public static class CameraBridgeLauncher
    {
        const string DirectoryOverrideVariable = "NSJ_CAMERA_BRIDGE_DIR";
        const string PidFileName = "camera_bridge.pid";
        const int ErrorTailLines = 15;

        static readonly object Sync = new object();
        static readonly Queue<string> ErrorTail = new Queue<string>();
        static Process _process;
        static volatile bool _stopping;
        static bool _quitHooked;

        public static bool IsRunning
        {
            get
            {
                try { return _process != null && !_process.HasExited; }
                catch (InvalidOperationException) { return false; }
            }
        }

        public static string BridgeDirectory
        {
            get
            {
                string overrideDir = Environment.GetEnvironmentVariable(DirectoryOverrideVariable);
                if (!string.IsNullOrWhiteSpace(overrideDir)) return overrideDir.Trim();
                string root = Directory.GetParent(Application.dataPath)?.FullName;   // project root in the Editor
                return root == null ? null : Path.Combine(root, "DL", "GestureRecognition");
            }
        }

        static string PidFile => Path.Combine(Application.temporaryCachePath, PidFileName);

        /// <summary>Call from the main thread after the shared memory is open and a frame was requested.</summary>
        public static void Start()
        {
            if (IsRunning) return;
            KillStaleProcess();

            string dir = BridgeDirectory;
            string python = dir == null ? null : Path.Combine(dir, ".venv", "Scripts", "python.exe");
            string script = dir == null ? null : Path.Combine(dir, "camera_bridge.py");
            if (python == null || !File.Exists(python) || !File.Exists(script))
            {
                Debug.Log($"[Hand camera] Webcam bridge not found in '{dir}' (needs .venv and camera_bridge.py). Draw with the mouse.");
                return;
            }

            var info = new ProcessStartInfo(python, $"-u \"{script}\"")
            {
                WorkingDirectory = dir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            info.EnvironmentVariables["PYTHONUNBUFFERED"] = "1";
            info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";

            lock (Sync) ErrorTail.Clear();
            try
            {
                _stopping = false;
                var process = new Process { StartInfo = info, EnableRaisingEvents = true };
                process.OutputDataReceived += OnOutput;
                process.ErrorDataReceived += OnError;
                process.Exited += OnExited;
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                _process = process;
                File.WriteAllText(PidFile, process.Id.ToString());
                if (!_quitHooked)
                {
                    Application.quitting += Stop;
                    _quitHooked = true;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Hand camera] Could not start the webcam bridge: {e.Message}");
                _process = null;
            }
        }

        public static void Stop()
        {
            Process process = _process;
            _process = null;
            if (process == null) return;
            _stopping = true;
            try
            {
                if (!process.HasExited) KillTree(process.Id);
                if (!process.HasExited) process.Kill();
                process.WaitForExit(1500);
            }
            catch (Exception) { /* already gone */ }
            finally
            {
                process.Dispose();
                TryDeletePidFile();
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _quitHooked = false;

        static void KillStaleProcess()
        {
            try
            {
                if (!File.Exists(PidFile)) return;
                if (int.TryParse(File.ReadAllText(PidFile).Trim(), out int pid))
                {
                    try
                    {
                        using (Process stale = Process.GetProcessById(pid))
                            if (!stale.HasExited && stale.ProcessName.StartsWith("python", StringComparison.OrdinalIgnoreCase))
                                KillTree(pid);
                    }
                    catch (ArgumentException) { /* no such process */ }
                }
                TryDeletePidFile();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Hand camera] Could not clean up a previous webcam bridge: {e.Message}");
            }
        }

        static void KillTree(int pid)
        {
            if (Application.platform != RuntimePlatform.WindowsEditor && Application.platform != RuntimePlatform.WindowsPlayer)
                return;
            var info = new ProcessStartInfo("taskkill", $"/PID {pid} /T /F")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (Process taskkill = Process.Start(info))
                taskkill?.WaitForExit(3000);
        }

        static void TryDeletePidFile()
        {
            try { if (File.Exists(PidFile)) File.Delete(PidFile); }
            catch (Exception) { }
        }

        static void OnOutput(object sender, DataReceivedEventArgs e)
        {
            string line = e.Data?.Trim();
            if (!string.IsNullOrEmpty(line) && line.StartsWith("Camera bridge ->", StringComparison.Ordinal))
                Debug.Log("[Hand camera] " + line);
        }

        static void OnError(object sender, DataReceivedEventArgs e)
        {
            string line = e.Data?.Trim();
            if (string.IsNullOrEmpty(line)) return;
            lock (Sync)
            {
                ErrorTail.Enqueue(line);
                while (ErrorTail.Count > ErrorTailLines) ErrorTail.Dequeue();
            }
        }

        static void OnExited(object sender, EventArgs e)
        {
            if (_stopping) return;
            int code = -1;
            try { code = ((Process)sender).ExitCode; } catch (Exception) { }
            string tail;
            lock (Sync) tail = string.Join("\n", ErrorTail);
            Debug.LogWarning($"[Hand camera] Webcam bridge stopped unexpectedly (exit code {code}). " +
                             "Is the camera used by another program (Zalo, browser, OBS)?\n" + tail);
        }
    }
}
