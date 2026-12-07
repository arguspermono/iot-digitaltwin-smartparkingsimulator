using System;
using UnityEngine;

[Serializable]
public class SlotData
{
    public string id;
    public bool occupied;
}

[Serializable]
public class ParkingPayload
{
    public string gate_in_status;  // "OPEN" atau "CLOSED"
    public string gate_out_status; // "OPEN" atau "CLOSED"
    public SlotData[] slots;
}

public class SensorReader : MonoBehaviour
{
    public static SensorReader Instance { get; private set; }

    [Header("Status Koneksi Hardware")]
    public bool isHardwareConnected = false;
    public float heartbeatTimeout = 6.0f;
    private float lastMessageTime;

    [Header("Mode Testing Tanpa Alat")]
    public bool useKeyboardSimulator = true;

    public event Action<string, bool> OnSlotStatusChanged;
    public event Action<bool> OnGateInStatusChanged;
    public event Action<bool> OnGateOutStatusChanged;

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
            ParkingPayload data = JsonUtility.FromJson<ParkingPayload>(jsonPayload);
            if (data != null)
            {
                if (!string.IsNullOrEmpty(data.gate_in_status))
                {
                    bool isInOpen = data.gate_in_status.Equals("OPEN", StringComparison.OrdinalIgnoreCase);
                    OnGateInStatusChanged?.Invoke(isInOpen);
                }

                if (!string.IsNullOrEmpty(data.gate_out_status))
                {
                    bool isOutOpen = data.gate_out_status.Equals("OPEN", StringComparison.OrdinalIgnoreCase);
                    OnGateOutStatusChanged?.Invoke(isOutOpen);
                }

                if (data.slots != null)
                {
                    foreach (SlotData slot in data.slots)
                    {
                        OnSlotStatusChanged?.Invoke(slot.id, slot.occupied);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogError($"[SensorReader] Gagal parsing JSON: {ex.Message}\nPayload: {jsonPayload}");
        }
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