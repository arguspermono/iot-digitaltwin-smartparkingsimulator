using System;
using System.Text.RegularExpressions;
using UnityEngine;

[Serializable]
public class SlotData
{
    public string id;              // "A1" (format lama) atau "1" (format ESP32 baru, id angka dibaca sebagai teks)
    public bool occupied;
}

[Serializable]
public class ParkingPayload
{
    // ---- Format lama (dipakai ParkingTrafficSimulator & tombol gate manual) ----
    public string gate_in_status;  // "OPEN" atau "CLOSED"
    public string gate_out_status; // "OPEN" atau "CLOSED"
    public SlotData[] slots;

    // ---- Format ESP32 baru (opsional, hanya terisi jika dikirim) ----
    public int total;
    public int available;
    public int occupied;
    public bool gateOpen;
    public bool entryGateOpen;
    public bool exitGateOpen;
    public float entryGateDist;
    public float exitGateDist;
    public int carEntryCount;
    public int carExitCount;
}

public class SensorReader : MonoBehaviour
{
    public static SensorReader Instance { get; private set; }

    [Header("Mapping ID Slot (ESP32 mengirim id angka)")]
    [Tooltip("id angka dari ESP32 -> ID slot Unity. Urutan: id pertama = elemen ke-0. Default: 1-4 = A1-A4, 5-8 = B1-B4.")]
    public string[] numericSlotMap = { "A1", "A2", "A3", "A4", "B1", "B2", "B3", "B4" };

    [Tooltip("Isi 1 jika ESP32 mulai menghitung dari id 1, isi 0 jika mulai dari id 0.")]
    public int numericIdStartsAt = 1;

    [Tooltip("Cadangan jika id angka di luar numericSlotMap: id 9 -> prefix + 9 (mis. 'A9').")]
    public string slotIdPrefix = "A";

    [Header("Status Koneksi Hardware")]
    public bool isHardwareConnected = false;
    public float heartbeatTimeout = 6.0f;
    private float lastMessageTime;

    [Header("Mode Testing Tanpa Alat")]
    public bool useKeyboardSimulator = true;

    public event Action<string, bool> OnSlotStatusChanged;
    public event Action<bool> OnGateInStatusChanged;
    public event Action<bool> OnGateOutStatusChanged;

    /// <summary>Data lengkap tiap pesan (total, jarak sensor gate, jumlah mobil masuk/keluar, dll.).</summary>
    public event Action<ParkingPayload> OnPayloadUpdated;

    /// <summary>Payload terakhir yang berhasil dibaca (null jika belum ada).</summary>
    public ParkingPayload LastPayload { get; private set; }

    // "id": 3  ->  "id": "3"  agar JsonUtility bisa membacanya ke field string
    private static readonly Regex NumericIdRegex = new Regex("(\"id\"\\s*:\\s*)(-?\\d+)", RegexOptions.Compiled);

    private bool[] dummyStates = new bool[10];
    private bool dummyGateInOpen = false;
    private bool dummyGateOutOpen = false;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);
    }

    private void Update()
    {
        if (!useKeyboardSimulator && isHardwareConnected)
        {
            if (Time.time - lastMessageTime > heartbeatTimeout)
            {
                isHardwareConnected = false;
                Debug.LogWarning("[SensorReader] Koneksi ke ESP32 terputus (Heartbeat timeout).");
            }
        }

        if (useKeyboardSimulator)
        {
            if (Input.GetKeyDown(KeyCode.Alpha1)) SimulateToggle("A1");
            if (Input.GetKeyDown(KeyCode.Alpha2)) SimulateToggle("A2");
            if (Input.GetKeyDown(KeyCode.Alpha3)) SimulateToggle("A3");
            if (Input.GetKeyDown(KeyCode.Alpha4)) SimulateToggle("A4");
            if (Input.GetKeyDown(KeyCode.Alpha5)) SimulateToggle("A5");
            if (Input.GetKeyDown(KeyCode.Alpha6)) SimulateToggle("B1");
            if (Input.GetKeyDown(KeyCode.Alpha7)) SimulateToggle("B2");
            if (Input.GetKeyDown(KeyCode.Alpha8)) SimulateToggle("B3");
            if (Input.GetKeyDown(KeyCode.Alpha9)) SimulateToggle("B4");
            if (Input.GetKeyDown(KeyCode.Alpha0)) SimulateToggle("B5");

            // Tekan G untuk Gate In, H untuk Gate Out
            if (Input.GetKeyDown(KeyCode.G))
            {
                dummyGateInOpen = !dummyGateInOpen;
                OnGateInStatusChanged?.Invoke(dummyGateInOpen);
            }
            if (Input.GetKeyDown(KeyCode.H))
            {
                dummyGateOutOpen = !dummyGateOutOpen;
                OnGateOutStatusChanged?.Invoke(dummyGateOutOpen);
            }
        }
    }

    public void OnMessageReceivedFromESP32(string jsonPayload)
    {
        isHardwareConnected = true;
        lastMessageTime = Time.time;

        try
        {
            // Format ESP32 baru mengirim id angka ("id":1). Ubah jadi teks dulu agar cocok dengan SlotData.id.
            string json = NumericIdRegex.Replace(jsonPayload, "$1\"$2\"");

            ParkingPayload data = JsonUtility.FromJson<ParkingPayload>(json);
            if (data != null)
            {
                // ---- Gate In: format lama diutamakan; field baru hanya dipakai jika memang dikirim ----
                if (!string.IsNullOrEmpty(data.gate_in_status))
                {
                    bool isInOpen = data.gate_in_status.Equals("OPEN", StringComparison.OrdinalIgnoreCase);
                    OnGateInStatusChanged?.Invoke(isInOpen);
                }
                else if (HasField(json, "entryGateOpen"))
                {
                    OnGateInStatusChanged?.Invoke(data.entryGateOpen);
                }
                else if (HasField(json, "gateOpen"))
                {
                    // firmware lama dengan satu gate: anggap sebagai Gate In
                    OnGateInStatusChanged?.Invoke(data.gateOpen);
                }

                // ---- Gate Out ----
                if (!string.IsNullOrEmpty(data.gate_out_status))
                {
                    bool isOutOpen = data.gate_out_status.Equals("OPEN", StringComparison.OrdinalIgnoreCase);
                    OnGateOutStatusChanged?.Invoke(isOutOpen);
                }
                else if (HasField(json, "exitGateOpen"))
                {
                    OnGateOutStatusChanged?.Invoke(data.exitGateOpen);
                }

                // ---- Slot: "A1" diteruskan apa adanya, angka dipetakan lewat numericSlotMap ----
                if (data.slots != null)
                {
                    foreach (SlotData slot in data.slots)
                    {
                        if (slot == null) continue;
                        string slotId = ResolveSlotId(slot.id);
                        if (string.IsNullOrEmpty(slotId)) continue;
                        OnSlotStatusChanged?.Invoke(slotId, slot.occupied);
                    }
                }

                LastPayload = data;
                OnPayloadUpdated?.Invoke(data);
            }
        }
        catch (Exception ex)
        {
            Debug.LogError($"[SensorReader] Gagal parsing JSON: {ex.Message}\nPayload: {jsonPayload}");
        }
    }

    // "A1" -> "A1";  "1" -> numericSlotMap[0] ("A1");  di luar map -> slotIdPrefix + angka
    private string ResolveSlotId(string rawId)
    {
        if (string.IsNullOrEmpty(rawId)) return null;
        rawId = rawId.Trim();

        int number;
        if (!int.TryParse(rawId, out number)) return rawId; // sudah berupa ID Unity (format lama)

        int index = number - numericIdStartsAt;
        if (numericSlotMap != null && index >= 0 && index < numericSlotMap.Length && !string.IsNullOrEmpty(numericSlotMap[index]))
            return numericSlotMap[index];

        return string.IsNullOrEmpty(slotIdPrefix) ? rawId : slotIdPrefix + number;
    }

    private static bool HasField(string json, string fieldName)
    {
        return json.IndexOf("\"" + fieldName + "\"", StringComparison.Ordinal) >= 0;
    }

    private void SimulateToggle(string slotId)
    {
        int index = (slotId.StartsWith("A") ? 0 : 5) + (int.Parse(slotId.Substring(1)) - 1);
        if (index >= 0 && index < dummyStates.Length)
        {
            dummyStates[index] = !dummyStates[index];
            OnSlotStatusChanged?.Invoke(slotId, dummyStates[index]);
        }
    }
}