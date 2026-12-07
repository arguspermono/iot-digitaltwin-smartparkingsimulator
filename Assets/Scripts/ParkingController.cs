using System.Collections.Generic;
using UnityEngine;
using TMPro;
using UnityEngine.UI;

public class ParkingController : MonoBehaviour
{
    public static ParkingController Instance { get; private set; }

    [Header("Daftar Slot Parkir (10 Slot)")]
    [Tooltip("Biarkan kosong jika ingin otomatis mengambil semua ParkingSlot di scene")]
    public List<ParkingSlot> parkingSlots = new List<ParkingSlot>();

    [Header("Referensi UI HUD (Opsional)")]
    public TextMeshProUGUI availableCountText;
    public TextMeshProUGUI occupiedCountText;
    public TextMeshProUGUI totalCountText;
    public TextMeshProUGUI connectionStatusText;
    public Image connectionStatusDot;

    private Dictionary<string, ParkingSlot> slotLookup = new Dictionary<string, ParkingSlot>();

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);
    }

    private void Start()
    {
        InitializeSlots();

        // Berlangganan event dari SensorReader
        if (SensorReader.Instance != null)
        {
            SensorReader.Instance.OnSlotStatusChanged += HandleSlotStatusChanged;
        }
        else
        {
            Debug.LogError("[ParkingController] SensorReader tidak ditemukan di Scene!");
        }

        UpdateSummaryUI();
    }

    private void OnDestroy()
    {
        if (SensorReader.Instance != null)
        {
            SensorReader.Instance.OnSlotStatusChanged -= HandleSlotStatusChanged;
        }
    }

    private void Update()
    {
        UpdateConnectionUI();
    }

    private void InitializeSlots()
    {
        // Auto-detect semua ParkingSlot di scene jika list belum diisi manual di Inspector
        if (parkingSlots.Count == 0)
        {
            parkingSlots.AddRange(FindObjectsByType<ParkingSlot>(FindObjectsSortMode.None));
        }

        slotLookup.Clear();
        foreach (ParkingSlot slot in parkingSlots)
        {
            if (!string.IsNullOrEmpty(slot.slotID) && !slotLookup.ContainsKey(slot.slotID))
            {
                slotLookup.Add(slot.slotID, slot);
            }
            else
            {
                Debug.LogWarning($"[ParkingController] Slot ID kosong atau duplikat pada objek: {slot.gameObject.name}");
            }
        }
    }

    private void HandleSlotStatusChanged(string slotId, bool isOccupied)
    {
        if (slotLookup.TryGetValue(slotId, out ParkingSlot targetSlot))
        {
            // Hanya update jika statusnya memang berubah (menghindari mobil ganti-ganti warna tiap heartbeat 3 detik)
            if (targetSlot.IsOccupied != isOccupied)
            {
                targetSlot.SetOccupied(isOccupied);
                UpdateSummaryUI();
            }
        }
        else
        {
            Debug.LogWarning($"[ParkingController] Menerima data untuk slot '{slotId}', tapi objek slot tersebut tidak ada di Scene.");
        }
    }

    public void UpdateSummaryUI()
    {
        int total = parkingSlots.Count;
        int occupied = 0;

        foreach (ParkingSlot slot in parkingSlots)
        {
            if (slot.IsOccupied) occupied++;
        }

        int available = total - occupied;

        if (totalCountText != null) totalCountText.text = total.ToString();
        if (availableCountText != null) availableCountText.text = available.ToString();
        if (occupiedCountText != null) occupiedCountText.text = occupied.ToString();
    }

    private void UpdateConnectionUI()
    {
        if (SensorReader.Instance == null) return;

        bool isSim = SensorReader.Instance.useKeyboardSimulator;
        bool isConnected = SensorReader.Instance.isHardwareConnected;

        if (connectionStatusText != null)
        {
            if (isSim)
                connectionStatusText.text = "MODE SIMULATOR (KEYBOARD 1-0)";
            else
                connectionStatusText.text = isConnected ? "HARDWARE CONNECTED" : "HARDWARE DISCONNECTED";
        }

        if (connectionStatusDot != null)
        {
            if (isSim)
                connectionStatusDot.color = Color.yellow;
            else
                connectionStatusDot.color = isConnected ? Color.green : Color.red;
        }
    }
}