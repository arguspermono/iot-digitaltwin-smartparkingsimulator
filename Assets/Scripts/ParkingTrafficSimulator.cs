using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class ParkingTrafficSimulator : MonoBehaviour
{
    [Header("Pengaturan Simulasi")]
    public List<string> activeSlotIDs = new List<string> { "A1", "A2", "A3", "A4", "A5", "B1", "B2", "B3", "B4", "B5" };

    [Header("Mode Otomatis (Demo Loop)")]
    public bool autoDemoTraffic = false;
    public float intervalDetik = 4.0f;

    [Header("Animasi Pergerakan Mobil")]
    public GameObject movingCar;
    public float carMoveSpeed = 5.0f;
    public float carTurnSpeed = 12.0f;

    [Header("Titik Jalur (Waypoints)")]
    public Transform wpEntryStart;
    public Transform wpEntryGate;
    public Transform wpAisleCenter;
    public Transform wpExitGate;
    public Transform wpExitEnd;

    private Dictionary<string, bool> simStates = new Dictionary<string, bool>();
    private Dictionary<string, ParkingSlot> slotObjects = new Dictionary<string, ParkingSlot>();
    private bool isBusy = false;

    private void Start()
    {
        if (SensorReader.Instance != null)
        {
            SensorReader.Instance.useKeyboardSimulator = false;
        }

        if (movingCar != null)
        {
            movingCar.SetActive(false);
        }

        ParkingSlot[] foundSlots = FindObjectsOfType<ParkingSlot>();
        foreach (ParkingSlot slot in foundSlots)
        {
            if (!string.IsNullOrEmpty(slot.slotID) && !slotObjects.ContainsKey(slot.slotID))
            {
                slotObjects.Add(slot.slotID, slot);
            }
        }

        foreach (string id in activeSlotIDs)
        {
            simStates[id] = false;
        }
        SendSimulatedJsonToSystem(gateInOpen: false, gateOutOpen: false);

        if (autoDemoTraffic)
        {
            StartCoroutine(AutoTrafficRoutine());
        }
    }

    private void Update()
    {
        if (isBusy) return;

        if (Input.GetKeyDown(KeyCode.I)) TrySimulateCarEnter();
        if (Input.GetKeyDown(KeyCode.O)) TrySimulateCarExit();
    }

    public void TrySimulateCarEnter()
    {
        List<string> emptySlots = new List<string>();
        foreach (var kvp in simStates)
        {
            if (!kvp.Value) emptySlots.Add(kvp.Key);
        }

        if (emptySlots.Count == 0)
        {
            Debug.Log("[Simulator] Parkiran PENUH! Tidak ada slot kosong.");
            return;
        }

        string chosenSlot = emptySlots[Random.Range(0, emptySlots.Count)];
        StartCoroutine(SimulateEnterSequence(chosenSlot));
    }

    public void TrySimulateCarExit()
    {
        List<string> occupiedSlots = new List<string>();
        foreach (var kvp in simStates)
        {
            if (kvp.Value) occupiedSlots.Add(kvp.Key);
        }

        if (occupiedSlots.Count == 0)
        {
            Debug.Log("[Simulator] Parkiran KOSONG! Tidak ada mobil yang bisa keluar.");
            return;
        }

        string chosenSlot = occupiedSlots[Random.Range(0, occupiedSlots.Count)];
        StartCoroutine(SimulateExitSequence(chosenSlot));
    }

    private Vector3 GetActualSlotPosition(string slotID)
    {
        ParkingSlot slot = slotObjects[slotID];
        if (slot.slotIndicatorRenderer != null)
        {
            return slot.slotIndicatorRenderer.transform.position;
        }
        return slot.transform.position;
    }

    private IEnumerator SimulateEnterSequence(string targetSlotID)
    {
        isBusy = true;
        Debug.Log($"[Simulator] Mobil datang menuju gerbang masuk -> {targetSlotID}...");

        if (movingCar != null && slotObjects.ContainsKey(targetSlotID) && wpEntryStart != null)
        {
            Vector3 slotPos = GetActualSlotPosition(targetSlotID);
            float carY = movingCar.transform.position.y;

            // 1. Muncul di titik awal & melaju ke depan Gate In
            movingCar.transform.position = new Vector3(wpEntryStart.position.x, carY, wpEntryStart.position.z);
            movingCar.transform.LookAt(new Vector3(wpEntryGate.position.x, carY, wpEntryGate.position.z));
            movingCar.SetActive(true);

            yield return StartCoroutine(MoveCarTo(new Vector3(wpEntryGate.position.x, carY, wpEntryGate.position.z)));

            // 2. Buka Gate In
            SendSimulatedJsonToSystem(gateInOpen: true, gateOutOpen: false);
            yield return new WaitForSeconds(0.6f);

            // 3. Masuk ke jalur tengah dulu (aman dari A5/B5) sebelum menyusuri lorong
            Vector3 aisleEntryPoint = new Vector3(wpAisleCenter.position.x, carY, wpAisleCenter.position.z);
            yield return StartCoroutine(MoveCarTo(aisleEntryPoint));

            // Tutup Gate In setelah mobil masuk lorong
            SendSimulatedJsonToSystem(gateInOpen: false, gateOutOpen: false);

            // 4. Lurus di lorong tengah sampai sejajar Z slot tujuan
            Vector3 aisleTurnPoint = new Vector3(wpAisleCenter.position.x, carY, slotPos.z);
            yield return StartCoroutine(MoveCarTo(aisleTurnPoint));

            // 5. Belok masuk tepat ke tengah petak parkir
            Vector3 finalParkPos = new Vector3(slotPos.x, carY, slotPos.z);
            yield return StartCoroutine(MoveCarTo(finalParkPos));

            movingCar.SetActive(false);
        }
        else
        {
            SendSimulatedJsonToSystem(gateInOpen: true, gateOutOpen: false);
            yield return new WaitForSeconds(1.2f);
        }

        simStates[targetSlotID] = true;
        SendSimulatedJsonToSystem(gateInOpen: false, gateOutOpen: false);
        Debug.Log($"[Simulator] Mobil terparkir di {targetSlotID}! Dashboard diperbarui.");

        isBusy = false;
    }

    private IEnumerator SimulateExitSequence(string targetSlotID)
    {
        isBusy = true;
        Debug.Log($"[Simulator] Mobil bersiap keluar dari {targetSlotID}...");

        simStates[targetSlotID] = false;
        SendSimulatedJsonToSystem(gateInOpen: false, gateOutOpen: false);

        if (movingCar != null && slotObjects.ContainsKey(targetSlotID) && wpExitEnd != null)
        {
            Vector3 slotPos = GetActualSlotPosition(targetSlotID);
            float carY = movingCar.transform.position.y;

            // 1. Munculkan mobil di slot, tetap menghadap ke sensor (membelakangi lorong)
            Vector3 aisleTurnPoint = new Vector3(wpAisleCenter.position.x, carY, slotPos.z);
            movingCar.transform.position = new Vector3(slotPos.x, carY, slotPos.z);

            Vector3 awayFromAisle = (movingCar.transform.position - aisleTurnPoint).normalized;
            if (awayFromAisle != Vector3.zero)
            {
                movingCar.transform.rotation = Quaternion.LookRotation(awayFromAisle);
            }
            movingCar.SetActive(true);

            // 2. Mundur perlahan ke tengah lorong (bokong keluar duluan)
            yield return StartCoroutine(ReverseCarTo(aisleTurnPoint));

            // 3. Putar kepala menghadap arah keluar, lalu melaju maju ke depan area gerbang
            Vector3 aisleExitPoint = new Vector3(wpAisleCenter.position.x, carY, wpAisleCenter.position.z);
            yield return StartCoroutine(MoveCarTo(aisleExitPoint));

            // 4. Belok ke depan Gate Out
            yield return StartCoroutine(MoveCarTo(new Vector3(wpExitGate.position.x, carY, wpExitGate.position.z)));

            // 5. Buka Gate Out & melaju keluar
            SendSimulatedJsonToSystem(gateInOpen: false, gateOutOpen: true);
            yield return new WaitForSeconds(0.6f);

            yield return StartCoroutine(MoveCarTo(new Vector3(wpExitEnd.position.x, carY, wpExitEnd.position.z)));

            movingCar.SetActive(false);
        }
        else
        {
            SendSimulatedJsonToSystem(gateInOpen: false, gateOutOpen: true);
            yield return new WaitForSeconds(1.2f);
        }

        SendSimulatedJsonToSystem(gateInOpen: false, gateOutOpen: false);
        Debug.Log("[Simulator] Mobil selesai keluar. Gate Out tertutup.");

        isBusy = false;
    }

    private IEnumerator ReverseCarTo(Vector3 targetPos)
    {
        // Mundur sedikit lebih pelan (70% kecepatan maju) tanpa memutar arah hadap
        float reverseSpeed = carMoveSpeed * 0.7f;
        while (Vector3.Distance(movingCar.transform.position, targetPos) > 0.05f)
        {
            movingCar.transform.position = Vector3.MoveTowards(movingCar.transform.position, targetPos, Time.deltaTime * reverseSpeed);
            yield return null;
        }
        movingCar.transform.position = targetPos;
    }

    private IEnumerator MoveCarTo(Vector3 targetPos) {
        while (Vector3.Distance(movingCar.transform.position, targetPos) > 0.05f)
        {
            Vector3 direction = (targetPos - movingCar.transform.position).normalized;
            if (direction != Vector3.zero)
            {
                Quaternion targetRotation = Quaternion.LookRotation(direction);
                // Putar lebih cepat agar tidak terlihat terseret
                movingCar.transform.rotation = Quaternion.Slerp(movingCar.transform.rotation, targetRotation, Time.deltaTime * carTurnSpeed);
            }

            // Hanya bergerak maju jika arah hadap sudah mendekati target (sudut < 25 derajat)
            if (Vector3.Angle(movingCar.transform.forward, direction) < 25f || direction == Vector3.zero)
            {
                movingCar.transform.position = Vector3.MoveTowards(movingCar.transform.position, targetPos, Time.deltaTime * carMoveSpeed);
            }

            yield return null;
        }
        movingCar.transform.position = targetPos;
    }

    private IEnumerator AutoTrafficRoutine()
    {
        while (autoDemoTraffic)
        {
            yield return new WaitForSeconds(intervalDetik);
            if (isBusy) continue;

            if (Random.value > 0.45f) TrySimulateCarEnter();
            else TrySimulateCarExit();
        }
    }

    private void SendSimulatedJsonToSystem(bool gateInOpen, bool gateOutOpen)
    {
        if (SensorReader.Instance == null) return;

        string gateInStr = gateInOpen ? "OPEN" : "CLOSED";
        string gateOutStr = gateOutOpen ? "OPEN" : "CLOSED";
        List<string> slotJsonItems = new List<string>();

        foreach (var kvp in simStates)
        {
            string occStr = kvp.Value ? "true" : "false";
            slotJsonItems.Add($"{{\"id\":\"{kvp.Key}\",\"occupied\":{occStr}}}");
        }

        string fullJson = $"{{\"gate_in_status\":\"{gateInStr}\",\"gate_out_status\":\"{gateOutStr}\",\"slots\":[{string.Join(",", slotJsonItems)}]}}";
        SensorReader.Instance.OnMessageReceivedFromESP32(fullJson);
    }
}