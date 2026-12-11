using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace SmartParking.Addons
{
    /// <summary>
    /// Reads ParkingSlot and GateController states (read-only) and updates
    /// the 4 World-Space 3D floating tooltips in real-time:
    ///   GATE IN: OPEN/CLOSED, GATE OUT: OPEN/CLOSED, BLOK A: X/4, BLOK B: X/4 (totals counted from active ParkingSlots)
    /// Text is colour-coded (green/yellow/red) using the same thresholds as the HUD sidebar.
    /// </summary>
    public class DynamicTooltipUpdater : MonoBehaviour
    {
        [Header("Tooltip Labels")]
        [SerializeField] private TMP_Text gateInLabel;
        [SerializeField] private TMP_Text gateOutLabel;
        [SerializeField] private TMP_Text blokALabel;
        [SerializeField] private TMP_Text blokBLabel;

        [Header("Status Dots (optional)")]
        [SerializeField] private Image gateInDot;
        [SerializeField] private Image gateOutDot;
        [SerializeField] private Image blokADot;
        [SerializeField] private Image blokBDot;
        [Tooltip("When true the label stays this colour and only the dot carries the status colour")]
        [SerializeField] private bool neutralText = true;
        [SerializeField] private Color textColor = new Color(0.953f, 0.957f, 0.965f, 1f);

        [Header("Update Interval (seconds)")]
        [SerializeField] private float updateInterval = 0.2f;

        [Header("Status Colors")]
        [SerializeField] private Color lowColor = new Color(0.133f, 0.773f, 0.369f, 1f);
        [SerializeField] private Color midColor = new Color(0.961f, 0.620f, 0.043f, 1f);
        [SerializeField] private Color highColor = new Color(0.937f, 0.267f, 0.267f, 1f);
        [SerializeField, Range(0f, 100f)] private float lowThreshold = 50f;
        [SerializeField, Range(0f, 100f)] private float highThreshold = 80f;

        private ParkingSlot[] _slots;
        private GateController[] _gates;
        private float _timer;

        private void Start()
        {
            _slots = FindObjectsOfType<ParkingSlot>();
            _gates = FindObjectsOfType<GateController>();
            UpdateTooltips();
        }

        private void Update()
        {
            _timer += Time.unscaledDeltaTime;
            if (_timer >= updateInterval)
            {
                _timer = 0f;
                UpdateTooltips();
            }
        }

        private Color ColorFor(float pct)
        {
            if (pct < lowThreshold) return lowColor;
            if (pct <= highThreshold) return midColor;
            return highColor;
        }

        private void Apply(TMP_Text label, Image dot, Color status)
        {
            if (label != null) label.color = neutralText ? textColor : status;
            if (dot != null) dot.color = status;
        }

        private void UpdateTooltips()
        {
            if (_slots != null)
            {
                int occA = 0, totA = 0;
                int occB = 0, totB = 0;

                foreach (var slot in _slots)
                {
                    if (slot == null || string.IsNullOrEmpty(slot.slotID)) continue;
                    string id = slot.slotID.ToUpperInvariant();
                    if (id.StartsWith("A"))
                    {
                        totA++;
                        if (slot.IsOccupied) occA++;
                    }
                    else if (id.StartsWith("B"))
                    {
                        totB++;
                        if (slot.IsOccupied) occB++;
                    }
                }

                if (totA == 0) totA = 4;
                if (totB == 0) totB = 4;

                if (blokALabel != null)
                {
                    blokALabel.text = "BLOK A: " + occA + "/" + totA;
                }
                Apply(blokALabel, blokADot, ColorFor(occA * 100f / totA));
                if (blokBLabel != null)
                {
                    blokBLabel.text = "BLOK B: " + occB + "/" + totB;
                }
                Apply(blokBLabel, blokBDot, ColorFor(occB * 100f / totB));
            }

            if (_gates != null)
            {
                foreach (var gate in _gates)
                {
                    if (gate == null) continue;
                    string state = gate.IsGateOpen ? "OPEN" : "CLOSED";
                    Color c = gate.IsGateOpen ? lowColor : highColor;
                    if (gate.gateType == GateController.GateType.Entry_In && gateInLabel != null)
                    {
                        gateInLabel.text = "GATE IN: " + state;
                    }
                    if (gate.gateType == GateController.GateType.Entry_In) Apply(gateInLabel, gateInDot, c);
                    else if (gate.gateType == GateController.GateType.Exit_Out && gateOutLabel != null)
                    {
                        gateOutLabel.text = "GATE OUT: " + state;
                    }
                    if (gate.gateType == GateController.GateType.Exit_Out) Apply(gateOutLabel, gateOutDot, c);
                }
            }
        }
    }
}
