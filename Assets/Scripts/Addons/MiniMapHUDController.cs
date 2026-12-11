using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace SmartParking.Addons
{
    /// <summary>
    /// Top-left "PETA SLOT PARKIR" mini-map (grid 2x4: A1-A4 / B1-B4) on the HUD canvas.
    /// Read-only: it polls ParkingSlot.IsOccupied (driven by SensorReader events) and recolours each
    /// cell - empty = light surface, occupied = Bright Yellow with Royal Blue text.
    /// Independent from the inactive FloatingDashboard mini-map (which is left untouched).
    /// </summary>
    [DisallowMultipleComponent]
    public class MiniMapHUDController : MonoBehaviour
    {
        [Serializable]
        public class Cell
        {
            public string slotID;
            public Image background;
            public TMP_Text label;
            [NonSerialized] public ParkingSlot slot;
            [NonSerialized] public float blend; // 0 = empty, 1 = occupied
        }

        [SerializeField] private List<Cell> cells = new List<Cell>();
        [SerializeField] private TMP_Text summaryText;

        [Header("Colors")]
        [SerializeField] private Color emptyColor = new Color(0.973f, 0.980f, 0.988f, 1f);   // #F8FAFC
        [SerializeField] private Color emptyTextColor = new Color(0f, 0.208f, 0.678f, 1f);  // #0035AD
        [SerializeField] private Color occupiedColor = new Color(0.957f, 0.882f, 0.106f, 1f); // #F4E11B
        [SerializeField] private Color occupiedTextColor = new Color(0f, 0.208f, 0.678f, 1f);
        [SerializeField] private float fadeSpeed = 10f;

        private float _rescanTimer;
        private int _lastOcc = -1, _lastTotal = -1;

        private void Start()
        {
            BindSlots();
            for (int i = 0; i < cells.Count; i++)
            {
                cells[i].blend = cells[i].slot != null && cells[i].slot.IsOccupied ? 1f : 0f;
                Apply(cells[i]);
            }
        }

        private void BindSlots()
        {
            var lookup = new Dictionary<string, ParkingSlot>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in FindObjectsOfType<ParkingSlot>())
            {
                if (!string.IsNullOrEmpty(s.slotID) && !lookup.ContainsKey(s.slotID)) lookup.Add(s.slotID, s);
            }
            foreach (var c in cells)
            {
                ParkingSlot s;
                c.slot = !string.IsNullOrEmpty(c.slotID) && lookup.TryGetValue(c.slotID, out s) ? s : null;
            }
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;

            _rescanTimer += dt;
            if (_rescanTimer > 2f)
            {
                _rescanTimer = 0f;
                foreach (var c in cells) { if (c.slot == null) { BindSlots(); break; } }
            }

            int occ = 0, total = 0;
            float k = 1f - Mathf.Exp(-fadeSpeed * dt);
            for (int i = 0; i < cells.Count; i++)
            {
                Cell c = cells[i];
                bool isOcc = c.slot != null && c.slot.IsOccupied;
                if (c.slot != null) total++;
                if (isOcc) occ++;

                float target = isOcc ? 1f : 0f;
                if (!Mathf.Approximately(c.blend, target))
                {
                    c.blend = Mathf.Lerp(c.blend, target, k);
                    if (Mathf.Abs(c.blend - target) < 0.01f) c.blend = target;
                    Apply(c);
                }
            }

            if (summaryText != null && (occ != _lastOcc || total != _lastTotal))
            {
                _lastOcc = occ;
                _lastTotal = total;
                summaryText.text = occ + "/" + total + " TERISI";
            }
        }

        private void Apply(Cell c)
        {
            if (c.background != null) c.background.color = Color.Lerp(emptyColor, occupiedColor, c.blend);
            if (c.label != null)
            {
                c.label.color = Color.Lerp(emptyTextColor, occupiedTextColor, c.blend);
                c.label.fontStyle = c.blend > 0.5f ? FontStyles.Bold : FontStyles.Normal;
            }
        }
    }
}
