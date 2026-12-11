using System;
using System.Collections.Concurrent;
using System.IO.Ports;
using System.Threading;
using UnityEngine;

namespace SmartParking.Addons
{
    /// <summary>
    /// Two-way USB serial bridge between Unity and the ESP32.
    ///
    /// Unity -> ESP32 (gate servos), one line per command, "\n" terminated:
    ///   GATE_IN:OPEN   GATE_IN:CLOSE   GATE_OUT:OPEN   GATE_OUT:CLOSE
    /// Triggered by the manual gate buttons in the HUD (SimulationModeController.GateInCommanded /
    /// GateOutCommanded) or directly through OpenGateIn() etc.
    ///
    /// ESP32 -> Unity (sensors), one JSON object per line, e.g.
    ///   {"gate_in_status":"CLOSED","gate_out_status":"CLOSED","slots":[{"id":"A1","occupied":true}]}
    /// Lines are read on a background thread and handed to SensorReader.OnMessageReceivedFromESP32 on the
    /// main thread - the same entry point the simulator uses - so the 3D twin and HUD react unchanged.
    /// Non-JSON lines (debug prints, ACKs) are only logged.
    ///
    /// Safe without hardware: every Open/Read/Write is wrapped in try-catch, failed connections are retried
    /// at most once every reconnectInterval seconds, and nothing is logged as an error.
    /// Requires Api Compatibility Level = .NET Framework (Project Settings > Player).
    /// </summary>
    [DisallowMultipleComponent]
    public class HardwareGateBridge : MonoBehaviour
    {
        [Header("Serial Port")]
        public string portName = "COM3";
        public int baudRate = 115200;

        [Tooltip("OFF = commands are only logged, the serial port is never touched")]
        public bool enableHardwareSync = true;

        [Tooltip("Write timeout in milliseconds (keeps Unity from freezing if the device stalls)")]
        public int writeTimeoutMs = 200;

        [Tooltip("Minimum seconds between connection attempts when the port is not available")]
        public float reconnectInterval = 3f;

        [Header("Sensor Input (ESP32 -> Unity)")]
        [Tooltip("Read JSON lines from the ESP32 and forward them to SensorReader")]
        public bool enableSensorInput = true;

        [Tooltip("Stop the keyboard dummy simulator in SensorReader once real data arrives")]
        public bool disableKeyboardSimulatorOnData = true;

        [Tooltip("Maximum lines processed per frame (protects the frame rate if the ESP32 floods the port)")]
        public int maxLinesPerFrame = 20;

        [Header("Prioritas Perintah Unity (anti bentrok)")]
        [Tooltip("Selama Unity menahan palang terbuka (tombol dashboard, keyboard I/O, alur mobil sensor), status gate dari ESP32 diabaikan sampai Unity memberi perintah tutup")]
        public bool unityCommandPriority = true;

        [Tooltip("Setelah Unity menutup palang, status gate dari ESP32 masih diabaikan selama sekian detik agar animasi tutup selesai")]
        public float hardwareGateIgnoreAfterClose = 1.5f;

        [Header("Source")]
        [Tooltip("Empty = found automatically")]
        [SerializeField] private SimulationModeController modeController;

        [Header("Debug")]
        [SerializeField] private bool logCommands = true;
        [Tooltip("Log every line received from the ESP32")]
        [SerializeField] private bool logIncoming = false;

        private SerialPort _port;
        private float _nextAttemptTime;
        private bool _warnedUnavailable;

        private Thread _readThread;
        private volatile bool _reading;
        private readonly ConcurrentQueue<string> _incoming = new ConcurrentQueue<string>();
        private const int MaxQueuedLines = 200;
        private int _linesReceived;
        private bool _firstDataLogged;

        // Gate state commanded by Unity (command priority)
        private bool _inHeldOpen, _outHeldOpen;
        private float _inReleaseAt, _outReleaseAt;
        private bool _sensorEventsHooked;

        public bool IsConnected { get { return _port != null && _port.IsOpen; } }
        public int LinesReceived { get { return _linesReceived; } }

        /// <summary>
        /// True only while a line read from the ESP32 (or InjectIncomingLine) is being handed to SensorReader.
        /// Listeners of SensorReader events can use it to tell real hardware data from Unity's own simulator /
        /// dashboard messages.
        /// </summary>
        public static bool IsForwardingHardwareData { get; private set; }

        /// <summary>Optional: rewrites each ESP32 JSON line before SensorReader sees it (set by SensorCarFlowController).</summary>
        public static System.Func<string, string> HardwareLineFilter;

        /// <summary>Set while a gate change is for the 3D twin only (no serial command to the ESP32).</summary>
        public static bool SuppressCommands;

        /// <summary>
        /// Single entry point for ANY real-hardware JSON (USB serial or Wi-Fi): runs the validation filter,
        /// marks the data as hardware (so SensorCarFlowController reacts to it) and hands it to SensorReader.
        /// Works even when this component is disabled.
        /// </summary>
        public static void ForwardHardwareLine(string line)
        {
            if (string.IsNullOrEmpty(line) || SensorReader.Instance == null) return;
            if (HardwareLineFilter != null)
            {
                try { line = HardwareLineFilter(line) ?? line; }
                catch (System.Exception ex) { Debug.LogWarning("[HardwareGateBridge] HardwareLineFilter gagal: " + ex.Message); }
            }
            IsForwardingHardwareData = true;
            try { SensorReader.Instance.OnMessageReceivedFromESP32(line); }
            finally { IsForwardingHardwareData = false; }
        }

        /// <summary>True while Unity owns Gate In (hardware gate status is being ignored).</summary>
        public bool IsGateInHeldByUnity { get { return _inHeldOpen || Time.unscaledTime < _inReleaseAt; } }
        /// <summary>True while Unity owns Gate Out (hardware gate status is being ignored).</summary>
        public bool IsGateOutHeldByUnity { get { return _outHeldOpen || Time.unscaledTime < _outReleaseAt; } }

        private void OnEnable()
        {
            if (modeController == null) modeController = FindObjectOfType<SimulationModeController>();
            if (modeController != null)
            {
                modeController.GateInCommanded += SendGateInCommand;
                modeController.GateOutCommanded += SendGateOutCommand;
            }
        }

        private void OnDisable()
        {
            if (modeController != null)
            {
                modeController.GateInCommanded -= SendGateInCommand;
                modeController.GateOutCommanded -= SendGateOutCommand;
            }
        }

        private void Start()
        {
            HookSensorEvents();
            if (enableHardwareSync) TryOpen(true);
        }

        // Gate events that do NOT come from the ESP32 are Unity commands (keyboard I/O in
        // ParkingTrafficSimulator, auto demo, SensorCarFlowController...). Mirror them to the hardware so
        // the physical servo and the 3D gate always agree.
        private void HookSensorEvents()
        {
            if (_sensorEventsHooked || SensorReader.Instance == null) return;
            SensorReader.Instance.OnGateInStatusChanged += OnUnityGateIn;
            SensorReader.Instance.OnGateOutStatusChanged += OnUnityGateOut;
            _sensorEventsHooked = true;
        }

        private void UnhookSensorEvents()
        {
            if (!_sensorEventsHooked || SensorReader.Instance == null) return;
            SensorReader.Instance.OnGateInStatusChanged -= OnUnityGateIn;
            SensorReader.Instance.OnGateOutStatusChanged -= OnUnityGateOut;
            _sensorEventsHooked = false;
        }

        private void OnUnityGateIn(bool open)
        {
            if (IsForwardingHardwareData || SuppressCommands) return; // hardware data / visual-only gate
            if (open && !_inHeldOpen) CommandGate(true, true);
            else if (!open && _inHeldOpen) CommandGate(true, false); // Unity only closes what it opened
        }

        private void OnUnityGateOut(bool open)
        {
            if (IsForwardingHardwareData || SuppressCommands) return;
            if (open && !_outHeldOpen) CommandGate(false, true);
            else if (!open && _outHeldOpen) CommandGate(false, false);
        }

        private void CommandGate(bool entry, bool open)
        {
            if (entry)
            {
                _inHeldOpen = open;
                if (!open) _inReleaseAt = Time.unscaledTime + hardwareGateIgnoreAfterClose;
                SendCommandToEsp32(open ? "GATE_IN:OPEN" : "GATE_IN:CLOSE");
            }
            else
            {
                _outHeldOpen = open;
                if (!open) _outReleaseAt = Time.unscaledTime + hardwareGateIgnoreAfterClose;
                SendCommandToEsp32(open ? "GATE_OUT:OPEN" : "GATE_OUT:CLOSE");
            }
        }

        /// <summary>Turns the serial link on/off at runtime (closes the port when switched off).</summary>
        public void SetHardwareSync(bool enabled)
        {
            enableHardwareSync = enabled;
            if (!enabled) ClosePort();
            else TryOpen(true);
        }

        private void Update()
        {
            // Keep trying to (re)connect in the background so sensor data starts flowing as soon as the
            // USB cable is plugged in, even if no gate button has been pressed yet.
            if (enableHardwareSync && enableSensorInput && !IsConnected) TryOpen(false);

            // Detect a reader thread that died (cable pulled) and reset the port so it can reconnect.
            if (_port != null && !_reading && _readThread != null && !_readThread.IsAlive)
            {
                Debug.LogWarning("[HardwareGateBridge] Koneksi " + portName + " terputus. Mencoba menyambung ulang...");
                ClosePort();
            }

            ProcessIncoming();
        }

        // ------------------------------------------------------------------ public API

        // Can be hooked directly to a Button's OnClick() in the Inspector.
        // Explicit commands are always sent, and give Unity priority over the hardware gate status.
        public void OpenGateIn()   => CommandGate(true, true);
        public void CloseGateIn()  => CommandGate(true, false);
        public void OpenGateOut()  => CommandGate(false, true);
        public void CloseGateOut() => CommandGate(false, false);

        /// <summary>Toggle helper used by SimulationModeController.GateInCommanded.</summary>
        public void SendGateInCommand(bool isOpen)
        {
            if (isOpen) OpenGateIn(); else CloseGateIn();
        }

        /// <summary>Toggle helper used by SimulationModeController.GateOutCommanded.</summary>
        public void SendGateOutCommand(bool isOpen)
        {
            if (isOpen) OpenGateOut(); else CloseGateOut();
        }

        /// <summary>
        /// Feeds one line through the same path as data read from the serial port. Useful for testing the
        /// ESP32 -> Unity pipeline without hardware.
        /// </summary>
        public void InjectIncomingLine(string line)
        {
            Enqueue(line);
        }

        // ------------------------------------------------------------------ serial: write

        /// <summary>
        /// Writes one line (command + newline) to the ESP32. Never throws: open/write failures are caught,
        /// logged as warnings and retried later.
        /// </summary>
        public void SendCommandToEsp32(string command)
        {
            if (string.IsNullOrEmpty(command)) return;

            if (!enableHardwareSync)
            {
                if (logCommands) Debug.Log("[HardwareGateBridge] " + command + "  (hardware sync OFF, tidak dikirim)");
                return;
            }

            if (!IsConnected && !TryOpen(false))
            {
                if (logCommands) Debug.Log("[HardwareGateBridge] " + command + "  (port " + portName + " tidak tersedia, dilewati)");
                return;
            }

            try
            {
                _port.WriteLine(command);
                if (logCommands) Debug.Log("[HardwareGateBridge] TX " + portName + " -> " + command);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[HardwareGateBridge] Gagal mengirim '" + command + "': " + ex.Message);
                ClosePort();
            }
        }

        // ------------------------------------------------------------------ serial: read

        private void StartReader()
        {
            if (!enableSensorInput || _port == null) return;
            _reading = true;
            SerialPort port = _port;
            _readThread = new Thread(() => ReadLoop(port))
            {
                IsBackground = true,
                Name = "HardwareGateBridge.Read"
            };
            _readThread.Start();
        }

        // Background thread: blocks on ReadLine (with timeout) and queues complete lines.
        private void ReadLoop(SerialPort port)
        {
            while (_reading)
            {
                try
                {
                    string line = port.ReadLine();
                    Enqueue(line);
                }
                catch (TimeoutException)
                {
                    // no data this period - keep waiting
                }
                catch (Exception)
                {
                    // port closed or device unplugged: stop; Update() resets the port and reconnects
                    break;
                }
            }
            _reading = false;
        }

        private void Enqueue(string line)
        {
            if (line == null) return;
            line = line.Trim();
            if (line.Length == 0) return;
            // garbled backlog right after the port opens (several half packets glued together): skip it
            if (line.IndexOf("{\"total\"", StringComparison.Ordinal) != line.LastIndexOf("{\"total\"", StringComparison.Ordinal)) return;
            if (_incoming.Count >= MaxQueuedLines)
            {
                string dropped;
                _incoming.TryDequeue(out dropped); // keep the newest data
            }
            _incoming.Enqueue(line);
        }

        // Main thread: forward queued lines to SensorReader.
        private void ProcessIncoming()
        {
            int budget = Mathf.Max(1, maxLinesPerFrame);
            string line;
            while (budget-- > 0 && _incoming.TryDequeue(out line))
            {
                _linesReceived++;
                if (logIncoming) Debug.Log("[HardwareGateBridge] RX " + portName + " <- " + line);

                if (line[0] != '{')
                {
                    // debug print / ACK from the ESP32 sketch
                    if (!logIncoming && logCommands) Debug.Log("[HardwareGateBridge] ESP32: " + line);
                    continue;
                }

                SensorReader reader = SensorReader.Instance;
                if (reader == null) continue;

                if (disableKeyboardSimulatorOnData && reader.useKeyboardSimulator)
                    reader.useKeyboardSimulator = false;

                if (!_firstDataLogged)
                {
                    _firstDataLogged = true;
                    Debug.Log("[HardwareGateBridge] Data sensor pertama diterima dari ESP32: " + line);
                }

                if (unityCommandPriority) line = HideHeldGateStatus(line);

                // Optional add-on filter (SensorCarFlowController): replaces raw IR slot values with the
                // validated slot state, so every UI only ever sees validated occupancy.
                if (HardwareLineFilter != null)
                {
                    try { line = HardwareLineFilter(line) ?? line; }
                    catch (System.Exception ex) { Debug.LogWarning("[HardwareGateBridge] HardwareLineFilter gagal: " + ex.Message); }
                }

                IsForwardingHardwareData = true;
                try { reader.OnMessageReceivedFromESP32(line); }
                finally { IsForwardingHardwareData = false; }
            }
        }

        // While Unity owns a gate, rename that gate's status keys so SensorReader ignores them (it only
        // reacts to fields that are present). Slot data and the rest of the payload pass through unchanged.
        private string HideHeldGateStatus(string line)
        {
            if (IsGateInHeldByUnity)
            {
                line = line.Replace("\"entryGateOpen\"", "\"entryGateOpen_heldByUnity\"")
                           .Replace("\"gateOpen\"", "\"gateOpen_heldByUnity\"")
                           .Replace("\"gate_in_status\"", "\"gate_in_status_heldByUnity\"");
            }
            if (IsGateOutHeldByUnity)
            {
                line = line.Replace("\"exitGateOpen\"", "\"exitGateOpen_heldByUnity\"")
                           .Replace("\"gate_out_status\"", "\"gate_out_status_heldByUnity\"");
            }
            return line;
        }

        // ------------------------------------------------------------------ connection

        private bool TryOpen(bool force)
        {
            if (IsConnected) return true;
            if (!force && Time.unscaledTime < _nextAttemptTime) return false;
            _nextAttemptTime = Time.unscaledTime + reconnectInterval;

            try
            {
                ClosePort();
                _port = new SerialPort(portName, baudRate)
                {
                    NewLine = "\n",
                    WriteTimeout = writeTimeoutMs,
                    ReadTimeout = writeTimeoutMs,
                    DtrEnable = false,
                    RtsEnable = false
                };
                _port.Open();
                _warnedUnavailable = false;
                Debug.Log("[HardwareGateBridge] Terhubung ke " + portName + " @ " + baudRate +
                          (enableSensorInput ? " (kirim perintah gate + baca data sensor)" : " (kirim perintah gate)"));
                StartReader();
                return true;
            }
            catch (Exception ex)
            {
                // Warn once; background retries stay silent until the port comes back.
                if (!_warnedUnavailable)
                {
                    _warnedUnavailable = true;
                    Debug.LogWarning("[HardwareGateBridge] Port " + portName + " belum bisa dibuka (" + ex.GetType().Name + "). Mode tanpa hardware, akan dicoba lagi tiap " + reconnectInterval + " detik.");
                }
                DisposePort();
                return false;
            }
        }

        private void ClosePort()
        {
            _reading = false;
            if (_port != null)
            {
                try { if (_port.IsOpen) _port.Close(); } // unblocks ReadLine in the reader thread
                catch (Exception) { /* ignore: port already gone */ }
            }
            if (_readThread != null)
            {
                try { if (_readThread.IsAlive) _readThread.Join(writeTimeoutMs + 300); }
                catch (Exception) { }
                _readThread = null;
            }
            DisposePort();
        }

        private void DisposePort()
        {
            if (_port == null) return;
            try { _port.Dispose(); }
            catch (Exception) { }
            _port = null;
        }

        private void OnApplicationQuit()
        {
            ClosePort();
        }

        private void OnDestroy()
        {
            UnhookSensorEvents();
            ClosePort();
        }
    }
}
