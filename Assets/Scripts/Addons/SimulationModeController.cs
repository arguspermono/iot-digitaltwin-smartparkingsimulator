using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace SmartParking.Addons
{
    /// <summary>
    /// "Mode Simulasi" segment in the HUD sidebar: OTOMATIS vs MANUAL.
    ///
    /// OTOMATIS: runs ParkingTrafficSimulator's own auto-traffic loop (its private AutoTrafficRoutine,
    ///           started through reflection so the core logic is reused unchanged).
    /// MANUAL:   pauses that loop and shows buttons to open/close Gate In and Gate Out. Gate commands
    ///           go through SensorReader.OnMessageReceivedFromESP32 - the same path the ESP32 and the
    ///           simulator use - so GateController, DashboardExtraUI log and the HUD all react normally.
    ///           Keyboard I / O (manual car in/out) from ParkingTrafficSimulator keeps working.
    ///
    /// No core script is modified. The only field written on the simulator is its public
    /// inspector flag autoDemoTraffic.
    /// </summary>
    [DisallowMultipleComponent]
    public class SimulationModeController : MonoBehaviour
    {
        public enum Mode { Otomatis, Manual }

        [Header("Mode")]
        [SerializeField] private Mode startMode = Mode.Manual;
        [SerializeField] private ParkingTrafficSimulator simulator;

        [Header("Segment Buttons")]
        [SerializeField] private Button autoButton;
        [SerializeField] private Button manualButton;
        [SerializeField] private Image autoImage;
        [SerializeField] private Image manualImage;
        [SerializeField] private TMP_Text autoLabel;
        [SerializeField] private TMP_Text manualLabel;

        [Header("Manual Controls")]
        [SerializeField] private GameObject manualControls;
        [SerializeField] private Button gateInButton;
        [SerializeField] private Button gateOutButton;
        [SerializeField] private Image gateInButtonImage;
        [SerializeField] private Image gateOutButtonImage;
        [SerializeField] private TMP_Text gateInButtonLabel;
        [SerializeField] private TMP_Text gateOutButtonLabel;

        [Header("Colors")]
        [SerializeField] private Color accentColor = new Color(0.231f, 0.510f, 0.965f, 1f);
        [SerializeField] private Color idleColor = new Color(0f, 0f, 0f, 0f);
        [SerializeField] private Color activeTextColor = new Color(0.953f, 0.957f, 0.965f, 1f);
        [SerializeField] private Color idleTextColor = new Color(0.580f, 0.640f, 0.720f, 1f);
        [SerializeField] private Color openColor = new Color(0.133f, 0.773f, 0.369f, 1f);
        [SerializeField] private Color buttonColor = new Color(0.165f, 0.184f, 0.224f, 1f);
        [Tooltip("Label colour of a gate button while that gate is OPEN")]
        [SerializeField] private Color openLabelColor = new Color(0.953f, 0.957f, 0.965f, 1f);

        private Mode _mode;
        private bool _initialised;
        private Coroutine _coreLoop;
        private Coroutine _fallbackLoop;
        private GateController[] _gates;
        private bool _evtIn, _evtOut;
        private MethodInfo _autoRoutine;
        private FieldInfo _busyField;

        public Mode CurrentMode { get { return _mode; } }

        /// <summary>Raised whenever this controller commands Gate In (true = open). Used by HardwareGateBridge.</summary>
        public event Action<bool> GateInCommanded;
        /// <summary>Raised whenever this controller commands Gate Out (true = open). Used by HardwareGateBridge.</summary>
        public event Action<bool> GateOutCommanded;

        private void Awake()
        {
            if (simulator == null) simulator = FindObjectOfType<ParkingTrafficSimulator>();

            // Take ownership of the auto loop before ParkingTrafficSimulator.Start() runs, so that it
            // can be paused / resumed cleanly. (All Awake calls happen before any Start call.)
            if (simulator != null) simulator.autoDemoTraffic = false;

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            _autoRoutine = typeof(ParkingTrafficSimulator).GetMethod("AutoTrafficRoutine", flags);
            _busyField = typeof(ParkingTrafficSimulator).GetField("isBusy", flags);
        }

        private void Start()
        {
            _gates = FindObjectsOfType<GateController>();

            if (SensorReader.Instance != null)
            {
                SensorReader.Instance.OnGateInStatusChanged += OnGateIn;
                SensorReader.Instance.OnGateOutStatusChanged += OnGateOut;
            }

            if (autoButton != null) autoButton.onClick.AddListener(SetOtomatis);
            if (manualButton != null) manualButton.onClick.AddListener(SetManual);
            if (gateInButton != null) gateInButton.onClick.AddListener(ToggleGateIn);
            if (gateOutButton != null) gateOutButton.onClick.AddListener(ToggleGateOut);

            SetMode(startMode);
        }

        private void OnDestroy()
        {
            if (SensorReader.Instance != null)
            {
                SensorReader.Instance.OnGateInStatusChanged -= OnGateIn;
                SensorReader.Instance.OnGateOutStatusChanged -= OnGateOut;
            }
            if (autoButton != null) autoButton.onClick.RemoveListener(SetOtomatis);
            if (manualButton != null) manualButton.onClick.RemoveListener(SetManual);
            if (gateInButton != null) gateInButton.onClick.RemoveListener(ToggleGateIn);
            if (gateOutButton != null) gateOutButton.onClick.RemoveListener(ToggleGateOut);
        }

        private void OnGateIn(bool open) { _evtIn = open; }
        private void OnGateOut(bool open) { _evtOut = open; }

        // ------------------------------------------------------------------ mode

        public void SetOtomatis() { SetMode(Mode.Otomatis); }
        public void SetManual() { SetMode(Mode.Manual); }

        public void SetMode(Mode mode)
        {
            if (_initialised && mode == _mode) return;
            _initialised = true;
            _mode = mode;

            if (mode == Mode.Otomatis)
            {
                // Close any gate the user left open, then hand control back to the simulator.
                bool inWasOpen = GateOpen(GateController.GateType.Entry_In, _evtIn);
                bool outWasOpen = GateOpen(GateController.GateType.Exit_Out, _evtOut);
                if (!IsBusy() && (inWasOpen || outWasOpen))
                    SendGates(false, false, inWasOpen, outWasOpen);
                StartAutoLoop();
            }
            else
            {
                StopAutoLoop();
            }

            if (manualControls != null) manualControls.SetActive(mode == Mode.Manual);
            RefreshSegment();
            RefreshGateButtons();
        }

        private void StartAutoLoop()
        {
            if (simulator == null) return;
            simulator.autoDemoTraffic = true;
            if (_coreLoop != null || _fallbackLoop != null) return;

            IEnumerator routine = _autoRoutine != null ? _autoRoutine.Invoke(simulator, null) as IEnumerator : null;
            if (routine != null)
                _coreLoop = simulator.StartCoroutine(routine);
            else
                _fallbackLoop = StartCoroutine(FallbackLoop());
        }

        private void StopAutoLoop()
        {
            if (simulator != null) simulator.autoDemoTraffic = false;
            if (_coreLoop != null && simulator != null) simulator.StopCoroutine(_coreLoop);
            if (_fallbackLoop != null) StopCoroutine(_fallbackLoop);
            _coreLoop = null;
            _fallbackLoop = null;
        }

        // Only used if the simulator's private routine cannot be found (e.g. renamed).
        private IEnumerator FallbackLoop()
        {
            while (_mode == Mode.Otomatis && simulator != null)
            {
                yield return new WaitForSeconds(simulator.intervalDetik);
                if (IsBusy()) continue;
                if (UnityEngine.Random.value > 0.45f) simulator.TrySimulateCarEnter();
                else simulator.TrySimulateCarExit();
            }
        }

        private bool IsBusy()
        {
            if (simulator == null || _busyField == null) return false;
            return (bool)_busyField.GetValue(simulator);
        }

        // ------------------------------------------------------------------ manual gates

        public void ToggleGateIn()
        {
            bool inOpen = GateOpen(GateController.GateType.Entry_In, _evtIn);
            bool outOpen = GateOpen(GateController.GateType.Exit_Out, _evtOut);
            SendGates(!inOpen, outOpen, true, false);
        }

        public void ToggleGateOut()
        {
            bool inOpen = GateOpen(GateController.GateType.Entry_In, _evtIn);
            bool outOpen = GateOpen(GateController.GateType.Exit_Out, _evtOut);
            SendGates(inOpen, !outOpen, false, true);
        }

        private void SendGates(bool inOpen, bool outOpen, bool notifyIn, bool notifyOut)
        {
            // Physical servos first (HardwareGateBridge listens), then the 3D twin.
            if (notifyIn && GateInCommanded != null) GateInCommanded(inOpen);
            if (notifyOut && GateOutCommanded != null) GateOutCommanded(outOpen);

            if (SensorReader.Instance == null) return;
            string json = "{\"gate_in_status\":\"" + (inOpen ? "OPEN" : "CLOSED") +
                          "\",\"gate_out_status\":\"" + (outOpen ? "OPEN" : "CLOSED") + "\"}";
            SensorReader.Instance.OnMessageReceivedFromESP32(json);
            RefreshGateButtons();
        }

        private bool GateOpen(GateController.GateType type, bool fallback)
        {
            if (_gates != null)
            {
                for (int i = 0; i < _gates.Length; i++)
                    if (_gates[i] != null && _gates[i].gateType == type) return _gates[i].IsGateOpen;
            }
            return fallback;
        }

        // ------------------------------------------------------------------ visuals

        private void LateUpdate()
        {
            if (_mode == Mode.Manual) RefreshGateButtons();
        }

        private void RefreshSegment()
        {
            bool auto = _mode == Mode.Otomatis;
            if (autoImage != null) autoImage.color = auto ? accentColor : idleColor;
            if (manualImage != null) manualImage.color = auto ? idleColor : accentColor;
            if (autoLabel != null) autoLabel.color = auto ? activeTextColor : idleTextColor;
            if (manualLabel != null) manualLabel.color = auto ? idleTextColor : activeTextColor;
        }

        private void RefreshGateButtons()
        {
            bool inOpen = GateOpen(GateController.GateType.Entry_In, _evtIn);
            bool outOpen = GateOpen(GateController.GateType.Exit_Out, _evtOut);
            StyleGateButton(gateInButtonImage, gateInButtonLabel, inOpen, "GATE IN");
            StyleGateButton(gateOutButtonImage, gateOutButtonLabel, outOpen, "GATE OUT");
        }

        private void StyleGateButton(Image img, TMP_Text label, bool open, string name)
        {
            if (img != null)
            {
                img.color = open ? openColor : buttonColor;
            }
            if (label != null)
            {
                string s = (open ? "TUTUP " : "BUKA ") + name;
                if (label.text != s) label.text = s;
                label.color = open ? openLabelColor : activeTextColor;
            }
        }
    }
}
