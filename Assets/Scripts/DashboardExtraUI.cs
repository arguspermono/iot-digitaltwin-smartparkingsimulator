using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class DashboardExtraUI : MonoBehaviour
{
    [Serializable]
    public struct MiniMapSlot
    {
        public string slotID;      // Contoh: A1, B1
        public Image slotImage;    // Image kotak di UI MiniMap
    }

    [Header("1. Jam & Tanggal")]
    public TextMeshProUGUI clockText;

    [Header("2. Persentase Okupansi")]
    public TextMeshProUGUI percentText;

    [Header("3. Status Gerbang")]
    public TextMeshProUGUI gateInText;
    public TextMeshProUGUI gateOutText;
    public Color gateOpenColor = new Color(0.2f, 0.9f, 0.3f, 1f);
    public Color gateClosedColor = new Color(0.95f, 0.3f, 0.3f, 1f);

    [Header("4. Log Aktivitas (Maks 5 Baris)")]
    public TextMeshProUGUI logText;
    public int maxLogLines = 5;

    [Header("5. Mini Map (Isi 10 Slot: A1-A5, B1-B5)")]
    public List<MiniMapSlot> miniMapSlots = new List<MiniMapSlot>();
    public Color slotAvailableColor = new Color(0.15f, 0.85f, 0.25f, 1f);
    public Color slotOccupiedColor = new Color(0.9f, 0.2f, 0.2f, 1f);

    // Penyimpan status sebelumnya agar Log tidak spam saat JSON masuk berulang
    private Dictionary<string, bool> slotStates = new Dictionary<string, bool>();
    private bool prevGateIn = false;
    private bool prevGateOut = false;
    private Queue<string> logQueue = new Queue<string>();

    private void Start()
    {
        // Inisialisasi status awal MiniMap
        foreach (var item in miniMapSlots)
        {
            if (!string.IsNullOrEmpty(item.slotID) && !slotStates.ContainsKey(item.slotID))
            {
                slotStates[item.slotID] = false;
                if (item.slotImage != null) item.slotImage.color = slotAvailableColor;
            }
        }

        if (SensorReader.Instance != null)
        {
            SensorReader.Instance.OnSlotStatusChanged += HandleSlotChanged;
            SensorReader.Instance.OnGateInStatusChanged += HandleGateInChanged;
            SensorReader.Instance.OnGateOutStatusChanged += HandleGateOutChanged;
        }

        UpdateGateUI(gateInText, "GATE IN", false);
        UpdateGateUI(gateOutText, "GATE OUT", false);
        UpdatePercentageUI();
        AddLog("Sistem monitor aktif.");
    }

    private void OnDestroy()
    {
        if (SensorReader.Instance != null)
        {
            SensorReader.Instance.OnSlotStatusChanged -= HandleSlotChanged;
            SensorReader.Instance.OnGateInStatusChanged -= HandleGateInChanged;
            SensorReader.Instance.OnGateOutStatusChanged -= HandleGateOutChanged;
        }
    }

    private void Update()
    {
        // Update Jam & Tanggal real-time
        if (clockText != null)
        {
            clockText.text = DateTime.Now.ToString("dd MMM yyyy | HH:mm:ss");
        }
    }

    private void HandleSlotChanged(string slotID, bool isOccupied)
    {
        // Cek apakah status benar-benar berubah dari sebelumnya
        bool hasPrevious = slotStates.TryGetValue(slotID, out bool prevOccupied);
        slotStates[slotID] = isOccupied;

        // Update warna kotak MiniMap
        foreach (var item in miniMapSlots)
        {
            if (item.slotID == slotID && item.slotImage != null)
            {
                item.slotImage.color = isOccupied ? slotOccupiedColor : slotAvailableColor;
                break;
            }
        }

        UpdatePercentageUI();

        // Catat ke Log hanya jika statusnya berubah
        if (!hasPrevious || prevOccupied != isOccupied)
        {
            if (isOccupied)
                AddLog($"Slot {slotID} terisi.");
            else if (hasPrevious) // Hindari log kosong saat startup awal
                AddLog($"Slot {slotID} kosong.");
        }
    }

    private void HandleGateInChanged(bool isOpen)
    {
        UpdateGateUI(gateInText, "GATE IN", isOpen);

        if (prevGateIn != isOpen)
        {
            prevGateIn = isOpen;
            AddLog(isOpen ? "Gate In DIBUKA." : "Gate In DITUTUP.");
        }
    }

    private void HandleGateOutChanged(bool isOpen)
    {
        UpdateGateUI(gateOutText, "GATE OUT", isOpen);

        if (prevGateOut != isOpen)
        {
            prevGateOut = isOpen;
            AddLog(isOpen ? "Gate Out DIBUKA." : "Gate Out DITUTUP.");
        }
    }

    private void UpdateGateUI(TextMeshProUGUI targetText, string label, bool isOpen)
    {
        if (targetText == null) return;

        // Pastikan warna dasar komponen tetap putih
        targetText.color = Color.white;

        // Konversi warna ke format Hex untuk Rich Text
        Color statusColor = isOpen ? gateOpenColor : gateClosedColor;
        string hexColor = ColorUtility.ToHtmlStringRGB(statusColor);
        string statusText = isOpen ? "OPEN" : "CLOSED";

        targetText.text = $"{label} \n <color=#{hexColor}>{statusText}</color>";
    }

    private void UpdatePercentageUI()
    {
        if (percentText == null || slotStates.Count == 0) return;

        int occupiedCount = 0;
        foreach (var state in slotStates.Values)
        {
            if (state) occupiedCount++;
        }

        float percent = ((float)occupiedCount / slotStates.Count) * 100f;
        percentText.text = $"KAPASITAS: {percent:0}%";
    }

    private void AddLog(string message)
    {
        if (logText == null) return;

        string timeStamp = DateTime.Now.ToString("HH:mm:ss");
        logQueue.Enqueue($"[{timeStamp}] {message}");

        while (logQueue.Count > maxLogLines)
        {
            logQueue.Dequeue();
        }

        logText.text = string.Join("\n", logQueue);
    }
}