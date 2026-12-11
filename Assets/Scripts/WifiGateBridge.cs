using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

namespace SmartParking.Addons
{
    /// <summary>
    /// ESP32 over local Wi-Fi (HTTP): polls /status for sensor data and sends /cmd gate commands.
    ///
    /// Data in : every JSON goes through HardwareGateBridge.ForwardHardwareLine (validation filter +
    ///           "real hardware" flag), exactly like USB serial data.
    /// Data out: gate changes that do NOT come from the ESP32 (keyboard I / O, auto mode, dashboard buttons)
    ///           are mirrored to the physical servo. While Unity holds a gate open, the ESP32's own gate
    ///           status is ignored so its auto-close cannot shut the 3D barrier on a passing car.
    ///           Sensor-driven animation (SensorCarFlowController) is visual only and sends nothing.
    /// </summary>
    [DisallowMultipleComponent]
    public class WifiGateBridge : MonoBehaviour
    {
        [Header("Konfigurasi Wi-Fi ESP32")]
        [Tooltip("Isi dengan alamat IP yang muncul di LCD 16x2 atau Serial Monitor ESP32")]
        public string esp32IpAddress = "192.168.1.100";

        [Tooltip("Interval pengambilan data sensor dalam detik (0.2 = 5 kali per detik)")]
        public float pollInterval = 0.2f;

        [Tooltip("Timeout koneksi HTTP dalam detik")]
        public int requestTimeoutSec = 2;

        [Header("Kontrol Sinkronisasi")]
        public bool enableWifiSync = true;
        public bool disableKeyboardSimulatorOnData = true;

        [Header("Prioritas Perintah Unity")]
        [Tooltip("Saat Unity memegang palang (tombol I/O, otomatis, dashboard), status palang dari ESP32 diabaikan agar palang 3D tidak menutup sendiri")]
        public bool unityCommandPriority = true;
        [Tooltip("Setelah Unity menutup palang, status palang dari ESP32 masih diabaikan sekian detik")]
        public float hardwareGateIgnoreAfterClose = 1.5f;

        [Header("Source")]
        [SerializeField] private SimulationModeController modeController;

        [Header("Debug")]
        [SerializeField] private bool logCommands = true;
        [SerializeField] private bool logIncoming = false;

        public bool IsConnected { get; private set; }
        public bool IsGateInHeldByUnity { get { return _inHeldOpen || Time.unscaledTime < _inReleaseAt; } }
        public bool IsGateOutHeldByUnity { get { return _outHeldOpen || Time.unscaledTime < _outReleaseAt; } }

        private bool _firstDataLogged;
        private bool _inHeldOpen, _outHeldOpen;
        private float _inReleaseAt, _outReleaseAt;
        private bool _sensorEventsHooked;
        private readonly Queue<string> _cmdQueue = new Queue<string>();
        private bool _cmdWorkerRunning;

        private string BaseUrl => $"http://{esp32IpAddress.Trim()}";

        private void OnEnable()
        {
            if (modeController == null) modeController = FindObjectOfType<SimulationModeController>();
            if (modeController != null)
            {
                modeController.GateInCommanded += SendGateInCommand;
                modeController.GateOutCommanded += SendGateOutCommand;
            }
            HookSensorEvents();
        }

        private void OnDisable()
        {
            if (modeController != null)
            {
                modeController.GateInCommanded -= SendGateInCommand;
                modeController.GateOutCommanded -= SendGateOutCommand;
            }
            UnhookSensorEvents();
            _cmdWorkerRunning = false;
        }

        private void Start()
        {
            HookSensorEvents(); // SensorReader may not have existed yet in OnEnable
            if (enableWifiSync)
            {
                StartCoroutine(PollSensorLoop());
            }
        }

        // Gate events that do NOT come from the ESP32 are Unity commands (keyboard I/O in
        // ParkingTrafficSimulator, auto demo...). Mirror them to the physical servo.
        private void HookSensorEvents()
        {
            if (_sensorEventsHooked || SensorReader.Instance == null) return;
            SensorReader.Instance.OnGateInStatusChanged += OnUnityGateIn;
            SensorReader.Instance.OnGateOutStatusChanged += OnUnityGateOut;
            _sensorEventsHooked = true;
        }

        private void UnhookSensorEvents()
        {
            if (!_sensorEventsHooked || SensorReader.Instance == null) { _sensorEventsHooked = false; return; }
            SensorReader.Instance.OnGateInStatusChanged -= OnUnityGateIn;
            SensorReader.Instance.OnGateOutStatusChanged -= OnUnityGateOut;
            _sensorEventsHooked = false;
        }

        private void OnUnityGateIn(bool open)
        {
            if (HardwareGateBridge.IsForwardingHardwareData || HardwareGateBridge.SuppressCommands) return;
            if (open && !_inHeldOpen) CommandGate(true, true);
            else if (!open && _inHeldOpen) CommandGate(true, false); // Unity only closes what it opened
        }

        private void OnUnityGateOut(bool open)
        {
            if (HardwareGateBridge.IsForwardingHardwareData || HardwareGateBridge.SuppressCommands) return;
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

        // ---------------- API Publik untuk Tombol UI Dashboard ----------------
        public void OpenGateIn() => CommandGate(true, true);
        public void CloseGateIn() => CommandGate(true, false);
        public void OpenGateOut() => CommandGate(false, true);
        public void CloseGateOut() => CommandGate(false, false);

        public void SendGateInCommand(bool isOpen) { if (isOpen) OpenGateIn(); else CloseGateIn(); }
        public void SendGateOutCommand(bool isOpen) { if (isOpen) OpenGateOut(); else CloseGateOut(); }

        /// <summary>Queues one command (sent one after another, so OPEN / CLOSE never arrive out of order).</summary>
        public void SendCommandToEsp32(string command)
        {
            if (string.IsNullOrEmpty(command)) return;
            if (!enableWifiSync)
            {
                if (logCommands) Debug.Log($"[WifiGateBridge] {command}  (Wi-Fi sync OFF, tidak dikirim)");
                return;
            }
            if (string.IsNullOrWhiteSpace(esp32IpAddress)) return;

            _cmdQueue.Enqueue(command);
            if (!_cmdWorkerRunning && isActiveAndEnabled) StartCoroutine(CommandWorker());
        }
        // ----------------------------------------------------------------------

        // While Unity owns a gate, rename that gate's status keys so SensorReader ignores them.
        private string HideHeldGateStatus(string json)
        {
            if (!unityCommandPriority) return json;
            if (IsGateInHeldByUnity)
            {
                json = json.Replace("\"entryGateOpen\"", "\"entryGateOpen_heldByUnity\"")
                           .Replace("\"gateOpen\"", "\"gateOpen_heldByUnity\"")
                           .Replace("\"gate_in_status\"", "\"gate_in_status_heldByUnity\"");
            }
            if (IsGateOutHeldByUnity)
            {
                json = json.Replace("\"exitGateOpen\"", "\"exitGateOpen_heldByUnity\"")
                           .Replace("\"gate_out_status\"", "\"gate_out_status_heldByUnity\"");
            }
            return json;
        }

        private void ForwardJson(string json)
        {
            if (!json.StartsWith("{") || SensorReader.Instance == null) return;

            if (disableKeyboardSimulatorOnData && SensorReader.Instance.useKeyboardSimulator)
                SensorReader.Instance.useKeyboardSimulator = false;

            if (!_firstDataLogged)
            {
                _firstDataLogged = true;
                Debug.Log($"[WifiGateBridge] Terhubung ke ESP32 ({esp32IpAddress}) via Wi-Fi!");
            }

            // same pipeline as USB serial: Unity gate priority + validation filter + "real hardware" flag
            HardwareGateBridge.ForwardHardwareLine(HideHeldGateStatus(json));
        }

        private IEnumerator PollSensorLoop()
        {
            while (true)
            {
                if (enableWifiSync && !string.IsNullOrWhiteSpace(esp32IpAddress))
                {
                    using (UnityWebRequest req = UnityWebRequest.Get($"{BaseUrl}/status"))
                    {
                        req.timeout = requestTimeoutSec;
                        yield return req.SendWebRequest();

                        if (req.result == UnityWebRequest.Result.Success)
                        {
                            IsConnected = true;
                            string json = req.downloadHandler.text.Trim();

                            if (logIncoming) Debug.Log($"[WifiGateBridge] RX <- {json}");
                            ForwardJson(json);
                        }
                        else
                        {
                            if (IsConnected)
                                Debug.LogWarning($"[WifiGateBridge] Koneksi Wi-Fi ke {esp32IpAddress} terputus: {req.error}");
                            IsConnected = false;
                        }
                    }
                }

                yield return new WaitForSeconds(Mathf.Max(0.1f, pollInterval));
            }
        }

        private IEnumerator CommandWorker()
        {
            _cmdWorkerRunning = true;
            while (_cmdQueue.Count > 0)
            {
                string command = _cmdQueue.Dequeue();
                string url = $"{BaseUrl}/cmd?c={UnityWebRequest.EscapeURL(command)}";
                using (UnityWebRequest req = UnityWebRequest.Get(url))
                {
                    req.timeout = requestTimeoutSec;
                    yield return req.SendWebRequest();

                    if (req.result == UnityWebRequest.Result.Success)
                    {
                        if (logCommands) Debug.Log($"[WifiGateBridge] TX Wi-Fi -> {command}");
                        ForwardJson(req.downloadHandler.text.Trim());
                    }
                    else
                    {
                        Debug.LogWarning($"[WifiGateBridge] Gagal kirim '{command}' ke {esp32IpAddress}: {req.error}");
                    }
                }
            }
            _cmdWorkerRunning = false;
        }
    }
}
