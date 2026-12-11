using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace SmartParking.Addons
{
    /// <summary>
    /// Presentation layer for the HUD "SidebarRight" (modern dark digital-twin style).
    ///
    /// READ-ONLY with respect to the core simulation. It only reads:
    ///   - ParkingSlot.IsOccupied        (state driven by SensorReader events)
    ///   - GateController.IsGateOpen     (state driven by SensorReader events)
    ///   - SensorReader / ParkingTrafficSimulator (connection mode)
    /// and never calls any setter on them, so GateController, ParkingTrafficSimulator,
    /// SensorReader and DashboardExtraUI keep their original behaviour.
    ///
    /// Note: DashboardExtraUI also writes to Percent_Text / GateIn_Text / GateOut_Text using its
    /// own text format. This component runs in LateUpdate, so the format defined here is the one
    /// that is finally rendered. Core logs and mini-map keep working unchanged.
    /// </summary>
    [DisallowMultipleComponent]
    public class ParkingSidebarController : MonoBehaviour
    {
        [Serializable]
        public class BlockView
        {
            [Tooltip("Slot ID prefix, e.g. A or B")] public string prefix = "A";
            public TMP_Text countText;
            public RectTransform fill;
            public Image fillImage;
            [NonSerialized] public float shown;
            [NonSerialized] public int lastOcc = -1;
            [NonSerialized] public int lastTot = -1;
            [NonSerialized] public string cached = "";
        }

        [Header("Header / Minimize")]
        [SerializeField] private RectTransform bodyRoot;      // MainPanel: mask + LayoutElement
        [SerializeField] private RectTransform bodyContent;   // BodyContent: VerticalLayoutGroup
        [SerializeField] private LayoutElement bodyLayout;
        [SerializeField] private Button minimizeButton;
        [SerializeField] private GameObject plusBar;          // vertical bar of the icon -> "+" when collapsed
        [SerializeField] private TMP_Text collapsedSummaryText;
        [SerializeField] private TMP_Text clockText;
        [SerializeField] private float collapseDuration = 0.25f;

        [Header("Hero Occupancy")]
        [SerializeField] private TMP_Text percentText;
        [SerializeField] private Image statusPillImage;
        [SerializeField] private TMP_Text statusPillText;
        [SerializeField] private RectTransform heroFill;
        [SerializeField] private Image heroFillImage;
        [SerializeField] private TMP_Text availableText;
        [SerializeField] private TMP_Text occupiedText;
        [SerializeField] private TMP_Text totalText;

        [Header("Per Block (A / B)")]
        [SerializeField] private BlockView[] blocks;

        [Header("Gate Badges")]
        [SerializeField] private TMP_Text gateInText;
        [SerializeField] private TMP_Text gateOutText;
        [SerializeField] private Image gateInBadge;
        [SerializeField] private Image gateOutBadge;

        [Header("Connection")]
        [SerializeField] private Image connectionDot;
        [SerializeField] private TMP_Text connectionText;

        [Header("Thresholds (% occupancy)")]
        [Tooltip("Below this value: green / LENGANG")]
        [SerializeField, Range(0f, 100f)] private float lowThreshold = 50f;
        [Tooltip("Up to and including this value: yellow / SEDANG. Above: red / PENUH")]
        [SerializeField, Range(0f, 100f)] private float highThreshold = 80f;

        [Header("Colors")]
        [SerializeField] private Color lowColor = new Color(0.133f, 0.773f, 0.369f, 1f);   // green
        [SerializeField] private Color midColor = new Color(0.961f, 0.620f, 0.043f, 1f);   // yellow
        [SerializeField] private Color highColor = new Color(0.937f, 0.267f, 0.267f, 1f);  // red
        [SerializeField] private Color mutedColor = new Color(0.580f, 0.640f, 0.720f, 1f);

        [Header("Theme (Bento)")]
        [Tooltip("Text colour inside the solid status pill")]
        [SerializeField] private Color pillTextColor = new Color(0f, 0.208f, 0.678f, 1f);
        [Tooltip("When false the 'X/4 Terisi' text keeps its own colour (better contrast on white cards)")]
        [SerializeField] private bool colorizeBlockText = false;
        [SerializeField] private Color gateOpenBg = new Color(0.957f, 0.882f, 0.106f, 1f);
        [SerializeField] private Color gateOpenText = new Color(0f, 0.208f, 0.678f, 1f);
        [SerializeField] private Color gateClosedBg = new Color(0.886f, 0.910f, 0.941f, 1f);
        [SerializeField] private Color gateClosedText = new Color(0.059f, 0.090f, 0.165f, 1f);
        [Tooltip("Dot colour when the data source is healthy (simulation running / ESP32 connected)")]
        [SerializeField] private Color connectionOkColor = new Color(0.133f, 0.773f, 0.369f, 1f);
        [Tooltip("Text colour of the connection label")]
        [SerializeField] private Color connectionTextColor = new Color(0.580f, 0.640f, 0.720f, 1f);
        [Tooltip("When false the collapsed summary keeps a fixed colour (better on light headers)")]
        [SerializeField] private bool tintCollapsedSummary = true;

        // ---- runtime state ----
        private ParkingSlot[] _slots;
        private GateController[] _gates;
        private ParkingTrafficSimulator _sim;
        private bool _evtGateIn, _evtGateOut;
        private float _rescanTimer;

        private int[] _blockTotal;
        private int[] _blockOcc;

        private bool _collapsed;
        private bool _animating;
        private Coroutine _anim;

        private float _heroShown;
        private int _lastPct = -1, _lastAvail = -1, _lastOcc = -1, _lastTotal = -1;
        private string _pctStr = "0%", _availStr = "0", _occStr = "0", _totalStr = "0", _summaryStr = "";

        private int _lastSecond = -1;
        private string _clockStr = "";

        private string _gateInOpenStr, _gateInClosedStr, _gateOutOpenStr, _gateOutClosedStr;

        public bool IsCollapsed { get { return _collapsed; } }

        private void Awake()
        {
            int n = blocks != null ? blocks.Length : 0;
            _blockTotal = new int[n];
            _blockOcc = new int[n];

            _gateInOpenStr = "<size=85%>GATE IN</size>  <b>OPEN</b>";
            _gateInClosedStr = "<size=85%>GATE IN</size>  <b>CLOSED</b>";
            _gateOutOpenStr = "<size=85%>GATE OUT</size>  <b>OPEN</b>";
            _gateOutClosedStr = "<size=85%>GATE OUT</size>  <b>CLOSED</b>";
        }

        private void Start()
        {
            RescanSources();

            if (SensorReader.Instance != null)
            {
                SensorReader.Instance.OnGateInStatusChanged += HandleGateIn;
                SensorReader.Instance.OnGateOutStatusChanged += HandleGateOut;
            }

            if (minimizeButton != null) minimizeButton.onClick.AddListener(Toggle);

            if (bodyContent != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(bodyContent);
                RefreshBodyHeight();
            }
            ApplyCollapsedVisuals();
        }

        private void OnDestroy()
        {
            if (SensorReader.Instance != null)
            {
                SensorReader.Instance.OnGateInStatusChanged -= HandleGateIn;
                SensorReader.Instance.OnGateOutStatusChanged -= HandleGateOut;
            }
            if (minimizeButton != null) minimizeButton.onClick.RemoveListener(Toggle);
        }

        private void HandleGateIn(bool open) { _evtGateIn = open; }
        private void HandleGateOut(bool open) { _evtGateOut = open; }

        private void RescanSources()
        {
            _slots = FindObjectsOfType<ParkingSlot>();
            _gates = FindObjectsOfType<GateController>();
            _sim = FindObjectOfType<ParkingTrafficSimulator>();
        }

        // ------------------------------------------------------------------ update loop

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;

            _rescanTimer += dt;
            if (_rescanTimer > 1f)
            {
                _rescanTimer = 0f;
                if (_slots == null || _slots.Length == 0 || _gates == null || _gates.Length == 0) RescanSources();
            }

            int total, occupied;
            ReadOccupancy(out total, out occupied);

            Color statusColor = UpdateHero(total, occupied, dt);
            UpdateBlocks(dt);
            UpdateGates();
            UpdateConnection();
            UpdateClock();
            UpdateCollapsedSummary(total, occupied, statusColor);

            if (!_collapsed && !_animating) RefreshBodyHeight();
        }

        private void ReadOccupancy(out int total, out int occupied)
        {
            total = 0;
            occupied = 0;
            Array.Clear(_blockTotal, 0, _blockTotal.Length);
            Array.Clear(_blockOcc, 0, _blockOcc.Length);
            if (_slots == null) return;

            for (int i = 0; i < _slots.Length; i++)
            {
                ParkingSlot s = _slots[i];
                if (s == null) continue;

                total++;
                bool occ = s.IsOccupied;
                if (occ) occupied++;

                string id = s.slotID;
                if (string.IsNullOrEmpty(id)) continue;

                for (int b = 0; b < blocks.Length; b++)
                {
                    string p = blocks[b].prefix;
                    if (!string.IsNullOrEmpty(p) && id.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                    {
                        _blockTotal[b]++;
                        if (occ) _blockOcc[b]++;
                        break;
                    }
                }
            }
        }

        private Color ColorFor(float pct)
        {
            if (pct < lowThreshold) return lowColor;
            if (pct <= highThreshold) return midColor;
            return highColor;
        }

        private static string LabelFor(float pct, float low, float high)
        {
            if (pct < low) return "LENGANG";
            if (pct <= high) return "SEDANG";
            return "PENUH";
        }

        private Color UpdateHero(int total, int occupied, float dt)
        {
            float pct = total > 0 ? occupied * 100f / total : 0f;
            int pctInt = Mathf.RoundToInt(pct);
            int available = total - occupied;
            Color statusColor = ColorFor(pct);

            if (pctInt != _lastPct) { _lastPct = pctInt; _pctStr = pctInt + "%"; }
            if (available != _lastAvail) { _lastAvail = available; _availStr = available.ToString(); }
            if (occupied != _lastOcc) { _lastOcc = occupied; _occStr = occupied.ToString(); }
            if (total != _lastTotal) { _lastTotal = total; _totalStr = total.ToString(); }

            SetText(percentText, _pctStr);
            SetText(availableText, _availStr);
            SetText(occupiedText, _occStr);
            SetText(totalText, _totalStr);

            if (statusPillText != null)
            {
                SetText(statusPillText, LabelFor(pct, lowThreshold, highThreshold));
                statusPillText.color = pillTextColor;
            }
            if (statusPillImage != null) statusPillImage.color = statusColor;

            float target = total > 0 ? Mathf.Clamp01((float)occupied / total) : 0f;
            _heroShown = Mathf.Lerp(_heroShown, target, 1f - Mathf.Exp(-12f * dt));
            if (Mathf.Abs(_heroShown - target) < 0.0005f) _heroShown = target;
            SetFill(heroFill, heroFillImage, _heroShown, statusColor);

            return statusColor;
        }

        private void UpdateBlocks(float dt)
        {
            for (int b = 0; b < blocks.Length; b++)
            {
                BlockView bv = blocks[b];
                int tot = _blockTotal[b];
                int occ = _blockOcc[b];

                if (occ != bv.lastOcc || tot != bv.lastTot)
                {
                    bv.lastOcc = occ;
                    bv.lastTot = tot;
                    bv.cached = occ + "/" + tot + " Terisi";
                }

                float frac = tot > 0 ? (float)occ / tot : 0f;
                Color c = ColorFor(frac * 100f);

                SetText(bv.countText, bv.cached);
                if (bv.countText != null && colorizeBlockText) bv.countText.color = c;

                bv.shown = Mathf.Lerp(bv.shown, frac, 1f - Mathf.Exp(-12f * dt));
                if (Mathf.Abs(bv.shown - frac) < 0.0005f) bv.shown = frac;
                SetFill(bv.fill, bv.fillImage, bv.shown, c);
            }
        }

        private bool ReadGate(GateController.GateType type, bool fallback)
        {
            if (_gates != null)
            {
                for (int i = 0; i < _gates.Length; i++)
                {
                    if (_gates[i] != null && _gates[i].gateType == type) return _gates[i].IsGateOpen;
                }
            }
            return fallback;
        }

        private void UpdateGates()
        {
            bool inOpen = ReadGate(GateController.GateType.Entry_In, _evtGateIn);
            bool outOpen = ReadGate(GateController.GateType.Exit_Out, _evtGateOut);

            ApplyGate(gateInText, gateInBadge, inOpen, _gateInOpenStr, _gateInClosedStr);
            ApplyGate(gateOutText, gateOutBadge, outOpen, _gateOutOpenStr, _gateOutClosedStr);
        }

        private void ApplyGate(TMP_Text label, Image badge, bool open, string openStr, string closedStr)
        {
            if (label != null)
            {
                SetText(label, open ? openStr : closedStr);
                label.color = open ? gateOpenText : gateClosedText;
            }
            if (badge != null) badge.color = open ? gateOpenBg : gateClosedBg;
        }

        private void UpdateConnection()
        {
            string msg;
            Color col;
            SensorReader sr = SensorReader.Instance;

            if (sr == null) { msg = "SENSOR TIDAK DITEMUKAN"; col = highColor; }
            else if (sr.useKeyboardSimulator) { msg = "SIMULATOR KEYBOARD"; col = midColor; }
            else if (_sim != null && _sim.isActiveAndEnabled) { msg = "SIMULASI AKTIF"; col = connectionOkColor; }
            else if (sr.isHardwareConnected) { msg = "ESP32 TERHUBUNG"; col = connectionOkColor; }
            else { msg = "ESP32 TERPUTUS"; col = highColor; }

            SetText(connectionText, msg);
            if (connectionText != null) connectionText.color = connectionTextColor;
            if (connectionDot != null) connectionDot.color = col;
        }

        private void UpdateClock()
        {
            if (clockText == null) return;
            DateTime now = DateTime.Now;
            if (now.Second != _lastSecond)
            {
                _lastSecond = now.Second;
                // Same format as DashboardExtraUI so both writers agree (no flicker).
                _clockStr = now.ToString("dd MMM yyyy | HH:mm:ss");
            }
            SetText(clockText, _clockStr);
        }

        private void UpdateCollapsedSummary(int total, int occupied, Color statusColor)
        {
            if (collapsedSummaryText == null || !_collapsed && !_animating) return;
            string s = _pctStr + " | " + occupied + "/" + total;
            if (!string.Equals(s, _summaryStr)) _summaryStr = s;
            SetText(collapsedSummaryText, _summaryStr);
            if (tintCollapsedSummary) collapsedSummaryText.color = statusColor;
        }

        // ------------------------------------------------------------------ helpers

        private static void SetText(TMP_Text t, string s)
        {
            if (t != null && !string.Equals(t.text, s)) t.text = s;
        }

        private static void SetFill(RectTransform fill, Image img, float v, Color c)
        {
            if (fill == null) return;
            v = Mathf.Clamp01(v);
            Vector2 max = fill.anchorMax;
            if (!Mathf.Approximately(max.x, v))
            {
                max.x = v;
                fill.anchorMax = max;
            }
            if (img != null)
            {
                img.color = c;
                img.enabled = v > 0.002f;
            }
        }

        // ------------------------------------------------------------------ minimize / expand

        public void Toggle()
        {
            SetCollapsed(!_collapsed);
        }

        public void SetCollapsed(bool collapsed)
        {
            if (bodyRoot == null || bodyLayout == null || bodyContent == null) return;
            _collapsed = collapsed;
            ApplyCollapsedVisuals();
            if (_anim != null) StopCoroutine(_anim);
            _anim = StartCoroutine(AnimateBody(collapsed));
        }

        private void ApplyCollapsedVisuals()
        {
            if (plusBar != null) plusBar.SetActive(_collapsed);
            if (collapsedSummaryText != null) collapsedSummaryText.gameObject.SetActive(_collapsed);
        }

        private void RefreshBodyHeight()
        {
            if (bodyLayout == null || bodyContent == null) return;
            float h = LayoutUtility.GetPreferredHeight(bodyContent);
            if (h > 0f && Mathf.Abs(bodyLayout.preferredHeight - h) > 0.5f) bodyLayout.preferredHeight = h;
        }

        private IEnumerator AnimateBody(bool collapse)
        {
            _animating = true;

            if (!collapse && !bodyRoot.gameObject.activeSelf)
            {
                bodyLayout.preferredHeight = 0f;
                bodyRoot.gameObject.SetActive(true);
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(bodyContent);
            float full = LayoutUtility.GetPreferredHeight(bodyContent);
            float from = bodyLayout.preferredHeight;
            float to = collapse ? 0f : full;

            float t = 0f;
            float dur = Mathf.Max(0.01f, collapseDuration);
            while (t < 1f)
            {
                t += Time.unscaledDeltaTime / dur;
                float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
                bodyLayout.preferredHeight = Mathf.Lerp(from, to, e);
                yield return null;
            }

            bodyLayout.preferredHeight = to;
            if (collapse) bodyRoot.gameObject.SetActive(false);

            _animating = false;
            _anim = null;
        }
    }
}
