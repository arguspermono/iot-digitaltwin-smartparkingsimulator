using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SmartParking.Addons
{
    /// <summary>
    /// Animates cars in the 3D twin from REAL hardware sensor data (ESP32 via HardwareGateBridge).
    ///
    /// Entry flow (guarded by the ENTRY LOCK)
    ///   1. Ultrasonic Gate In detects a car -> open Gate In, spawn ONE car, drive it to the aisle-center point.
    ///   2. An IR slot sensor turns occupied (debounced) -> that car drives into the slot.
    ///   The entry lock stays on from the Gate In trigger until the car has fully arrived in its slot; every
    ///   Gate In trigger in between is ignored.
    ///
    /// Exit flow (guarded by the EXIT LOCK)
    ///   1. An IR slot sensor turns empty (debounced) on a slot that was fully parked -> a car reverses out
    ///      and waits before Gate Out.
    ///   2. Ultrasonic Gate Out detects a car -> open Gate Out, drive out, despawn, close.
    ///   The exit lock stays on from the slot trigger until the car has despawned behind Gate Out. Slots that
    ///   empty in the meantime do not start a second car: they queue (their parked car stays visible) and
    ///   leave one by one after the previous car has despawned.
    ///
    /// IR debounce: a slot change only counts after the raw sensor value has stayed the same for
    /// irDebounceSeconds, so a brief touch / flicker never spawns or removes a car.
    ///
    /// NO INSTANT SPAWN: a car can only enter through Gate In. If an IR slot turns occupied while no car
    /// waits at the aisle center (and none is driving in), the event is ignored completely: no 3D car is
    /// shown in that slot and the dashboard keeps it empty. For sensor-driven slots this
    /// controller hides the static car that ParkingController would switch on, unless a car really parked there.
    ///
    /// SINGLE SOURCE OF TRUTH: every ESP32 line passes through FilterHardwareLine (HardwareGateBridge.HardwareLineFilter)
    /// before SensorReader parses it. The raw IR value is kept here (debounce / flow), and the value forwarded to
    /// SensorReader is the VALIDATED state (= a car really parked via Gate In). So ParkingController, MiniMap,
    /// Sidebar, Tooltip and DashboardExtraUI only ever see validated occupancy. Validated changes (car arrived /
    /// car starts leaving) are pushed to SensorReader immediately.
    ///
    /// Only reacts to data that really comes from the ESP32 (HardwareGateBridge.IsForwardingHardwareData),
    /// so the keyboard / auto simulator never triggers it. Core scripts are not modified.
    /// </summary>
    [DisallowMultipleComponent]
    public class SensorCarFlowController : MonoBehaviour
    {
        [Header("Referensi (kosong = dicari otomatis)")]
        [SerializeField] private ParkingTrafficSimulator simulator;
        [Tooltip("Model mobil yang di-clone. Kosong = movingCar milik ParkingTrafficSimulator")]
        [SerializeField] private GameObject carTemplate;

        [Header("Sensor Ultrasonik (cm)")]
        [Tooltip("Gate In dianggap mendeteksi mobil jika 0 < entryGateDist < nilai ini")]
        public float entryTriggerCm = 8f;
        [Tooltip("Gate Out dianggap mendeteksi mobil jika 0 < exitGateDist < nilai ini")]
        public float exitTriggerCm = 8f;
        [Tooltip("Jeda minimum antar trigger dari sensor yang sama (detik)")]
        public float retriggerCooldown = 1.5f;

        [Header("Sensor Infrared Slot")]
        [Tooltip("Perubahan status IR baru dianggap sah jika bertahan selama sekian detik (anti flicker / sentuhan sesaat)")]
        [Range(0f, 3f)] public float irDebounceSeconds = 0.75f;
        [Tooltip("Slot baru dianggap KOSONG jika sensor terus membaca kosong selama sekian detik (mobil mainan sering terputus-putus)")]
        [Range(0.5f, 10f)] public float irEmptySeconds = 3f;

        [Header("Titik Tunggu (jarak dari garis palang, unit dunia)")]
        [Tooltip("Mobil masuk menunggu di jalur tengah, sekian unit setelah palang Gate In")]
        public float aisleWaitAfterGate = 3f;
        [Tooltip("Mobil keluar menunggu sekian unit sebelum palang Gate Out")]
        public float exitWaitBeforeGate = 3.5f;

        [Header("Animasi")]
        public float moveSpeed = 5f;
        public float turnSpeed = 12f;
        [Tooltip("Waktu tunggu setelah perintah buka palang sebelum mobil melaju (detik)")]
        public float gateOpenDelay = 0.8f;

        [Header("Debug")]
        [SerializeField] private bool logEvents = true;

        private class FlowCar
        {
            public GameObject go;
            public string targetSlot;
        }

        // ---- entry ----
        private bool _entryBusy;        // ENTRY LOCK: Gate In trigger -> car arrived in its slot
        private FlowCar _entering;      // driving from the entry gate to the aisle point
        private FlowCar _aisleCar;      // waiting at the aisle point (no slot yet)
        private string _pendingSlot;    // slot confirmed while the car was still driving in

        // ---- exit ----
        private FlowCar _exitCar;       // EXIT LOCK: slot trigger -> despawned behind Gate Out
        private bool _exitWaiting;
        private Coroutine _exitDrive;   // drive from the slot to the exit gate (can be cancelled)
        private bool _exitLeaving;      // already passing Gate Out: no way back
        private readonly List<string> _exitQueue = new List<string>();

        // ---- slots ----
        private readonly Dictionary<string, ParkingSlot> _slots = new Dictionary<string, ParkingSlot>();
        private readonly Dictionary<string, bool> _raw = new Dictionary<string, bool>();
        private readonly Dictionary<string, float> _rawSince = new Dictionary<string, float>();
        private readonly Dictionary<string, bool> _confirmed = new Dictionary<string, bool>();
        private readonly HashSet<string> _parked = new HashSet<string>();               // cars that really arrived via Gate In
        private readonly HashSet<string> _hwSlots = new HashSet<string>();              // slots currently driven by the ESP32
        private readonly Dictionary<string, GameObject> _parkedModel = new Dictionary<string, GameObject>(); // the one model shown per parked slot

        // Start "detected" so a sensor that is already blocked at connect time does not spawn a car;
        // it must read clear once before the first trigger.
        private bool _entryPrev = true, _exitPrev = true;
        private float _lastEntryTrigger = -99f, _lastExitTrigger = -99f;
        private int _carCounter;
        private bool _hooked;
        // ---- missed-trigger protection ----
        [Tooltip("Sinyal Gate Out yang datang sebelum mobil 3D siap disimpan selama sekian detik")]
        public float exitRequestMemory = 15f;
        private float _exitRequestUntil = -1f;  // Gate Out detected early: leave as soon as the car is ready
        private bool _entryPending;             // Gate In detected while locked, car still standing at the sensor
        [Tooltip("Jarak ultrasonik harus bertahan di bawah ambang selama sekian detik (anti pemicu palsu)")]
        [Range(0f, 2f)] public float gateConfirmSeconds = 0.4f;
        private float _entrySince = -1f, _exitSince = -1f; // when the current detection started
        private bool _gateInShown, _gateOutShown; // 3D gate opened by this flow (visual only)

        // keyboard / auto simulator slot states (read via reflection, core script unchanged)
        private Dictionary<string, bool> _simStates;

        private bool _pushing; // true while this controller sends a validated slot state through SensorReader

        // {"id":1,"occupied":true}  or  {"id":"A2","occupied":false}
        private static readonly Regex SlotObjRegex = new Regex(
            "\\{\\s*\"id\"\\s*:\\s*\"?([^\",}\\s]+)\"?\\s*,\\s*\"occupied\"\\s*:\\s*(true|false)\\s*\\}",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public bool IsEntryBusy { get { return _entryBusy; } }
        public bool IsExitBusy { get { return _exitCar != null; } }
        public bool HasCarWaitingAtAisle { get { return _aisleCar != null; } }
        public bool HasCarAtExit { get { return _exitCar != null; } }
        public int ExitQueueCount { get { return _exitQueue.Count; } }

        private void Start()
        {
            if (simulator == null) simulator = FindObjectOfType<ParkingTrafficSimulator>();
            if (carTemplate == null && simulator != null) carTemplate = simulator.movingCar;

            foreach (var s in FindObjectsOfType<ParkingSlot>())
                if (!string.IsNullOrEmpty(s.slotID) && !_slots.ContainsKey(s.slotID)) _slots.Add(s.slotID, s);

            if (SensorReader.Instance != null)
            {
                SensorReader.Instance.OnSlotStatusChanged += OnSlotRaw;
                SensorReader.Instance.OnPayloadUpdated += OnPayload;
                _hooked = true;
            }
            HardwareGateBridge.HardwareLineFilter = FilterHardwareLine;

            if (simulator != null)
            {
                var f = typeof(ParkingTrafficSimulator).GetField("simStates",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (f != null) _simStates = f.GetValue(simulator) as Dictionary<string, bool>;
            }
        }

        private void OnDestroy()
        {
            if (HardwareGateBridge.HardwareLineFilter == (System.Func<string, string>)FilterHardwareLine)
                HardwareGateBridge.HardwareLineFilter = null;
            if (_hooked && SensorReader.Instance != null)
            {
                SensorReader.Instance.OnSlotStatusChanged -= OnSlotRaw;
                SensorReader.Instance.OnPayloadUpdated -= OnPayload;
            }
        }

        private void Update()
        {
            // A car that was refused because the lane was busy and is STILL at the Gate In sensor gets in now.
            if (_entryPending && !_entryBusy && _entryPrev) { _entryPending = false; TriggerGateIn(); }

            // IR debounce: confirm a slot change only after it has been stable long enough.
            List<string> changed = null;
            foreach (var kv in _raw)
            {
                bool conf;
                _confirmed.TryGetValue(kv.Key, out conf);
                if (kv.Value != conf && Time.time - _rawSince[kv.Key] >= (kv.Value ? irDebounceSeconds : irEmptySeconds))
                {
                    if (changed == null) changed = new List<string>();
                    changed.Add(kv.Key);
                }
            }
            if (changed == null) return;
            foreach (var id in changed)
            {
                bool occ = _raw[id];
                _confirmed[id] = occ;
                if (occ) OnSlotFilled(id); else OnSlotEmptied(id);
            }
        }

        private void LateUpdate()
        {
            // NO INSTANT SPAWN: ParkingController/ParkingSlot turn a car model on as soon as IR says occupied.
            // For slots driven by the real sensor, a parked car is shown ONLY if it arrived through Gate In
            // (_parked). Slot colour / HUD follow the same validated state (FilterHardwareLine).
            foreach (var id in _hwSlots)
            {
                ParkingSlot slot;
                if (!_slots.TryGetValue(id, out slot) || slot.carModels == null) continue;
                GameObject keep = _parked.Contains(id) ? ParkedModelFor(id, slot) : null;
                foreach (var m in slot.carModels)
                {
                    if (m == null) continue;
                    bool want = m == keep;
                    if (m.activeSelf != want) m.SetActive(want);
                }
            }
        }

        private GameObject ParkedModelFor(string id, ParkingSlot slot)
        {
            GameObject model;
            if (_parkedModel.TryGetValue(id, out model) && model != null) return model;
            model = null;
            foreach (var m in slot.carModels) if (m != null && m.activeSelf) { model = m; break; }
            if (model == null) foreach (var m in slot.carModels) if (m != null) { model = m; break; }
            _parkedModel[id] = model;
            return model;
        }

        // ------------------------------------------------------------------ sensor input

        private void OnSlotRaw(string slotId, bool occupied)
        {
            // Hardware lines already carry the validated value (FilterHardwareLine); own pushes are validated too.
            if (HardwareGateBridge.IsForwardingHardwareData || _pushing) return;
            if (!_slots.ContainsKey(slotId)) return;
            // Keyboard I/O and auto mode share the same truth: their parked cars are valid parked cars.
            if (occupied) _parked.Add(slotId);
            else if (_parked.Remove(slotId))
            {
                _parkedModel.Remove(slotId);
                _exitQueue.Remove(slotId);
            }
        }

        // Tell the keyboard simulator about sensor cars, so I never parks on top of them / wipes them.
        private void SyncSimulator(string slotId, bool occupied)
        {
            if (_simStates != null && _simStates.ContainsKey(slotId)) _simStates[slotId] = occupied;
        }

        /// <summary>
        /// Runs on every ESP32 line before SensorReader parses it: records the RAW IR value of each slot and
        /// rewrites it to the VALIDATED value (true only while a car that came through Gate In is parked there).
        /// </summary>
        private string FilterHardwareLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return line;
            // while a 3D car passes, the firmware's auto-close must not drop the 3D barrier on it
            if (_gateInShown) line = line.Replace("\"entryGateOpen\":false", "\"entryGateOpen\":true");
            if (_gateOutShown) line = line.Replace("\"exitGateOpen\":false", "\"exitGateOpen\":true");
            if (line.IndexOf("\"slots\"", System.StringComparison.Ordinal) < 0) return line;
            return SlotObjRegex.Replace(line, m =>
            {
                string slotId = ResolveSlotId(m.Groups[1].Value);
                if (slotId == null || !_slots.ContainsKey(slotId)) return m.Value; // unknown slot: untouched
                bool rawOcc = string.Equals(m.Groups[2].Value, "true", System.StringComparison.OrdinalIgnoreCase);
                RecordRaw(slotId, rawOcc);

                Group g = m.Groups[2];
                int at = g.Index - m.Index;
                return m.Value.Substring(0, at) + (IsValidOccupied(slotId) ? "true" : "false") + m.Value.Substring(at + g.Length);
            });
        }

        private void RecordRaw(string slotId, bool occupied)
        {
            _hwSlots.Add(slotId);
            bool prev;
            if (_raw.TryGetValue(slotId, out prev) && prev == occupied) return; // heartbeat repeat
            float held = _rawSince.ContainsKey(slotId) ? Time.time - _rawSince[slotId] : 0f;
            _raw[slotId] = occupied;
            _rawSince[slotId] = Time.time;
            Log("IR " + slotId + " mentah: " + (occupied ? "TERDETEKSI" : "tidak terdeteksi") + " (t=" + Time.time.ToString("0.0") + "s, keadaan sebelumnya " + held.ToString("0.0") + "s)");
            // No state change here: the raw value only counts after the debounce (Update).
        }

        /// <summary>Validated occupancy: a car that came in through Gate In is parked in this slot.</summary>
        public bool IsValidOccupied(string slotId) { return _parked.Contains(slotId); }

        // Same mapping as SensorReader (numeric ESP32 id -> Unity slot id), using its public settings.
        private static string ResolveSlotId(string rawId)
        {
            if (string.IsNullOrEmpty(rawId)) return null;
            rawId = rawId.Trim();
            int number;
            if (!int.TryParse(rawId, out number)) return rawId;
            SensorReader r = SensorReader.Instance;
            if (r == null) return null;
            int index = number - r.numericIdStartsAt;
            if (r.numericSlotMap != null && index >= 0 && index < r.numericSlotMap.Length && !string.IsNullOrEmpty(r.numericSlotMap[index]))
                return r.numericSlotMap[index];
            return string.IsNullOrEmpty(r.slotIdPrefix) ? rawId : r.slotIdPrefix + number;
        }

        // Publishes a validated slot change to SensorReader -> ParkingController, MiniMap, Sidebar, Tooltip, DashboardExtraUI.
        private void PushValidSlot(string slotId, bool occupied)
        {
            if (SensorReader.Instance == null) return;
            _pushing = true;
            try
            {
                SensorReader.Instance.OnMessageReceivedFromESP32(
                    "{\"slots\":[{\"id\":\"" + slotId + "\",\"occupied\":" + (occupied ? "true" : "false") + "}]}");
            }
            finally { _pushing = false; }
            Log("Status valid " + slotId + " = " + (occupied ? "TERISI" : "KOSONG") + " (dashboard diperbarui).");
        }

        private void OnPayload(ParkingPayload p)
        {
            if (!HardwareGateBridge.IsForwardingHardwareData || p == null) return;

            bool entryNow = p.entryGateDist > 0f && p.entryGateDist < entryTriggerCm;
            // A single stray reading must not create a car: the detection has to last gateConfirmSeconds.
            if (!entryNow) { _entrySince = -1f; _entryPrev = false; _entryPending = false; }
            else
            {
                if (_entrySince < 0f) _entrySince = Time.time;
                if (!_entryPrev && Time.time - _entrySince >= gateConfirmSeconds)
                {
                    _entryPrev = true; // consumed: the sensor must read clear before the next car
                    if (Time.time - _lastEntryTrigger >= retriggerCooldown)
                    {
                        _lastEntryTrigger = Time.time;
                        TriggerGateIn();
                    }
                }
            }

            bool exitNow = p.exitGateDist > 0f && p.exitGateDist < exitTriggerCm;
            if (!exitNow) { _exitSince = -1f; _exitPrev = false; }
            else
            {
                if (_exitSince < 0f) _exitSince = Time.time;
                if (!_exitPrev && Time.time - _exitSince >= gateConfirmSeconds)
                {
                    _exitPrev = true;
                    if (Time.time - _lastExitTrigger >= retriggerCooldown)
                    {
                        _lastExitTrigger = Time.time;
                        TriggerGateOut();
                    }
                }
            }
        }

        // ------------------------------------------------------------------ triggers (public for testing)

        /// <summary>Ultrasonic Gate In detected a car.</summary>
        [ContextMenu("Test: Trigger Gate In")]
        public void TriggerGateIn()
        {
            if (_entryBusy)
            {
                _entryPending = true;
                Log("Trigger Gate In DIABAIKAN: mobil sebelumnya belum selesai parkir di slot.");
                return;
            }
            if (_aisleCar != null || _entering != null)
            {
                Log("Trigger Gate In DIABAIKAN: masih ada mobil di jalur masuk / aisle center.");
                return;
            }
            if (!HasFreeSlot())
            {
                Log("Trigger Gate In diabaikan: semua slot terisi.");
                return;
            }
            if (!CanAnimate()) return;
            _entryBusy = true;
            StartCoroutine(EntryRoutine());
        }

        /// <summary>Ultrasonic Gate Out detected a car.</summary>
        [ContextMenu("Test: Trigger Gate Out")]
        public void TriggerGateOut()
        {
            if (_exitCar != null && _exitWaiting)
            {
                StartCoroutine(LeaveRoutine(_exitCar));
                return;
            }

            // a car that came in but never parked can leave again (otherwise the entry lane stays locked)
            if (_exitCar == null && _aisleCar != null && !AnyParkedSlotEmptying())
            {
                FlowCar car = _aisleCar;
                _aisleCar = null;
                _entryBusy = false;
                _exitCar = car;
                Log("Gate Out terpicu saat mobil masih di aisle center (belum parkir) -> mobil keluar lagi.");
                StartCoroutine(LeaveRoutine(car));
                return;
            }

            if (_exitCar != null || _parked.Count > 0)
            {
                _exitRequestUntil = Time.time + exitRequestMemory;
                Log("Gate Out terpicu lebih dulu -> disimpan, mobil langsung keluar begitu sampai di exit gate.");
                return;
            }
            Log("Trigger Gate Out diabaikan: tidak ada mobil di area parkir.");
        }

        private bool AnyParkedSlotEmptying()
        {
            foreach (var id in _parked)
            {
                bool raw;
                if (_raw.TryGetValue(id, out raw) && !raw && _confirmed.ContainsKey(id) && _confirmed[id]) return true;
            }
            return false;
        }

        /// <summary>Emergency reset: removes all animated cars and releases every lock.</summary>
        [ContextMenu("Reset Flow (hapus mobil animasi & buka kunci)")]
        public void ResetFlow()
        {
            StopAllCoroutines();
            foreach (var t in FindObjectsOfType<Transform>())
                if (t != null && t.name.StartsWith("SensorFlowCar_")) Destroy(t.gameObject);
            _entering = _aisleCar = _exitCar = null;
            _entryBusy = _exitWaiting = false;
            _entryPending = false;
            _exitRequestUntil = -1f;
            _exitLeaving = false;
            _pendingSlot = null;
            _exitQueue.Clear();
            foreach (var kv in _slots) kv.Value.SetOccupied(kv.Value.IsOccupied); // non-sensor slots: restore visuals
            SetGate(true, false);
            SetGate(false, false);
            Log("Flow di-reset.");
        }

        // ------------------------------------------------------------------ confirmed (debounced) slot changes

        private void OnSlotFilled(string slotId)
        {
            bool wasQueued = _exitQueue.Remove(slotId);
            if (_parked.Contains(slotId))
            {
                // the parked car never really left (sensor went back to occupied)
                Log("Slot " + slotId + " terisi lagi -> mobil yang sudah terparkir tetap di tempat" + (wasQueued ? " (dikeluarkan dari antrean keluar)." : "."));
                return;
            }

            if (_aisleCar != null && _aisleCar.targetSlot == null)
            {
                FlowCar car = _aisleCar;
                car.targetSlot = slotId;
                _aisleCar = null;
                Log("Slot " + slotId + " terisi -> mobil di aisle center menuju " + slotId + ".");
                StartCoroutine(ParkRoutine(car, slotId));
            }
            else if (_entering != null && _pendingSlot == null)
            {
                // the car already passed Gate In and is on its way to the aisle: send it here once it arrives
                _pendingSlot = slotId;
                Log("Slot " + slotId + " terisi saat mobil masih masuk -> diarahkan ke " + slotId + " setelah tiba.");
            }
            else if (_exitCar != null && _exitCar.targetSlot == slotId && !_exitLeaving)
            {
                // the car never really left: cancel the exit and put it back
                if (_exitDrive != null) StopCoroutine(_exitDrive);
                FlowCar car = _exitCar;
                _exitCar = null;
                _exitWaiting = false;
                _exitRequestUntil = -1f;
                _entryBusy = true;
                Log("Slot " + slotId + " terdeteksi lagi sebelum mobil lewat Gate Out -> mobil kembali ke " + slotId + ".");
                StartCoroutine(ParkRoutine(car, slotId));
            }
            else
            {
                Log("Slot " + slotId + " terisi -> DIABAIKAN TOTAL: tidak ada mobil yang menunggu di aisle center (mobil hanya bisa masuk lewat Gate In). Mobil 3D tidak dimunculkan & dashboard tetap kosong.");
            }
        }

        private void OnSlotEmptied(string slotId)
        {
            if (_pendingSlot == slotId) _pendingSlot = null;

            if (!_parked.Contains(slotId))
            {
                Log("Slot " + slotId + " kosong -> DIABAIKAN: slot belum terparkir sempurna (flicker / mobil belum sampai).");
                return;
            }

            if (_exitCar != null)
            {
                if (!_exitQueue.Contains(slotId)) _exitQueue.Add(slotId); // stays in _parked -> stays visible
                Log("Slot " + slotId + " kosong -> exit gate masih dipakai, mobil " + slotId + " menunggu giliran (antrean: " + _exitQueue.Count + ").");
                return;
            }

            StartExit(slotId);
        }

        private void StartExit(string slotId)
        {
            _parked.Remove(slotId); // static car disappears, the animated car takes over
            _parkedModel.Remove(slotId);
            SyncSimulator(slotId, false);
            PushValidSlot(slotId, false); // dashboard: slot empty at the same moment the car starts leaving
            if (!CanAnimate()) return;
            Log("Slot " + slotId + " kosong -> mobil keluar menuju exit gate.");
            _exitDrive = StartCoroutine(ExitToWaitRoutine(slotId));
        }

        private void StartNextQueuedExit()
        {
            while (_exitQueue.Count > 0 && _exitCar == null)
            {
                string next = _exitQueue[0];
                _exitQueue.RemoveAt(0);
                bool conf;
                _confirmed.TryGetValue(next, out conf);
                if (conf || !_parked.Contains(next)) continue; // re-occupied meanwhile: car stays parked
                StartExit(next);
            }
        }

        // ------------------------------------------------------------------ routines

        private IEnumerator EntryRoutine()
        {
            FlowCar car = new FlowCar();
            _entering = car;
            float y = carTemplate.transform.position.y;

            Vector3 start = Flat(simulator.wpEntryStart.position, y);
            Vector3 gate = Flat(simulator.wpEntryGate.position, y);
            car.go = Spawn(start, gate - start);
            Log("Gate In mendeteksi mobil -> mobil masuk (kunci masuk AKTIF).");

            yield return null; // leave the hardware message dispatch so the gate command counts as a Unity command
            SetGate(true, true); // open at once, like the physical barrier
            yield return Move(car.go, gate);
            yield return new WaitForSeconds(gateOpenDelay);

            yield return Move(car.go, AisleWaitPoint(y));
            SetGate(true, false);

            _entering = null;
            _aisleCar = car;
            Log("Mobil menunggu di aisle center.");

            if (_pendingSlot != null)
            {
                string slotId = _pendingSlot;
                _pendingSlot = null;
                ParkingSlot s;
                bool conf;
                _confirmed.TryGetValue(slotId, out conf);
                if (_slots.TryGetValue(slotId, out s) && conf)
                {
                    car.targetSlot = slotId;
                    _aisleCar = null;
                    Log("Mobil di aisle center menuju " + slotId + ".");
                    StartCoroutine(ParkRoutine(car, slotId));
                }
            }
        }

        private IEnumerator ParkRoutine(FlowCar car, string slotId)
        {
            float y = carTemplate.transform.position.y;
            Vector3 slotPos = Flat(SlotPosition(slotId), y);
            Vector3 aisle = Flat(simulator.wpAisleCenter.position, y);

            yield return Move(car.go, new Vector3(aisle.x, y, slotPos.z));
            yield return Move(car.go, slotPos);

            Destroy(car.go);

            _parkedModel.Remove(slotId);
            _parked.Add(slotId); // from now on the slot shows exactly one parked car (LateUpdate)
            _hwSlots.Add(slotId);
            SyncSimulator(slotId, true);
            PushValidSlot(slotId, true); // dashboard: slot filled at the same moment the car arrives

            _entryBusy = false; // ENTRY LOCK released only once the car is fully parked
            Log("Mobil terparkir sempurna di " + slotId + " (kunci masuk DILEPAS).");

            // Only if the sensor has ALREADY been empty for irEmptySeconds (the real car truly left while the
            // 3D car was driving in) does it go out again. Shorter dropouts: the car holds in the slot.
            bool conf;
            if (_confirmed.TryGetValue(slotId, out conf) && !conf)
            {
                yield return new WaitForSeconds(2f);
                if (_confirmed.TryGetValue(slotId, out conf) && !conf && _parked.Contains(slotId))
                {
                    Log("Sensor " + slotId + " sudah lama kosong -> mobil keluar lagi.");
                    OnSlotEmptied(slotId);
                }
            }
        }

        private IEnumerator ExitToWaitRoutine(string slotId)
        {
            FlowCar car = new FlowCar { targetSlot = slotId };
            _exitCar = car;
            _exitWaiting = false;
            _exitLeaving = false;
            float y = carTemplate.transform.position.y;

            Vector3 slotPos = Flat(SlotPosition(slotId), y);
            Vector3 aisle = Flat(simulator.wpAisleCenter.position, y);
            Vector3 aisleTurn = new Vector3(aisle.x, y, slotPos.z);

            // parked facing the sensor (away from the aisle), reverse out first
            car.go = Spawn(slotPos, slotPos - aisleTurn);
            Log("Kunci keluar AKTIF (" + slotId + ").");
            yield return Reverse(car.go, aisleTurn);
            yield return Move(car.go, ExitWaitPoint(y));

            _exitWaiting = true;
            Log("Mobil dari " + slotId + " menunggu di exit gate.");

            if (Time.time <= _exitRequestUntil)
            {
                _exitRequestUntil = -1f;
                StartCoroutine(LeaveRoutine(car));
            }
        }

        private IEnumerator LeaveRoutine(FlowCar car)
        {
            _exitWaiting = false;
            _exitLeaving = true;
            float y = carTemplate.transform.position.y;
            Log("Gate Out mendeteksi mobil -> mobil keluar.");

            yield return null; // leave the hardware message dispatch (see EntryRoutine)
            SetGate(false, true);
            yield return new WaitForSeconds(gateOpenDelay);

            yield return Move(car.go, Flat(simulator.wpExitGate.position, y));
            yield return Move(car.go, Flat(simulator.wpExitEnd.position, y));

            Destroy(car.go);
            SetGate(false, false);
            _exitCar = null; // EXIT LOCK released only after despawn
            _exitLeaving = false;
            Log("Mobil keluar & despawn, Gate Out ditutup (kunci keluar DILEPAS).");

            StartNextQueuedExit();
        }

        // ------------------------------------------------------------------ helpers

        // Gate-only JSON through SensorReader: drives the 3D gate and (via HardwareGateBridge) the servo.
        private void SetGate(bool entry, bool open)
        {
            if (SensorReader.Instance == null) return;
            if (entry) _gateInShown = open; else _gateOutShown = open;
            string key = entry ? "gate_in_status" : "gate_out_status";
            // 3D only: the ESP32 already moves the physical servo from its own ultrasonic sensor.
            HardwareGateBridge.SuppressCommands = true;
            try { SensorReader.Instance.OnMessageReceivedFromESP32("{\"" + key + "\":\"" + (open ? "OPEN" : "CLOSED") + "\"}"); }
            finally { HardwareGateBridge.SuppressCommands = false; }
        }

        private bool CanAnimate()
        {
            if (simulator == null || carTemplate == null || simulator.wpEntryStart == null || simulator.wpEntryGate == null ||
                simulator.wpAisleCenter == null || simulator.wpExitGate == null || simulator.wpExitEnd == null)
            {
                Log("Animasi dilewati: waypoint / model mobil ParkingTrafficSimulator belum lengkap.");
                return false;
            }
            return true;
        }

        private bool HasFreeSlot()
        {
            foreach (var s in _slots.Values) if (!s.IsOccupied) return true;
            return false;
        }

        private float GateZ(GateController.GateType type, float fallback)
        {
            foreach (var g in FindObjectsOfType<GateController>())
                if (g.gateType == type) return g.transform.position.z;
            return fallback;
        }

        private Vector3 AisleWaitPoint(float y)
        {
            Vector3 aisle = simulator.wpAisleCenter.position;
            float gateZ = GateZ(GateController.GateType.Entry_In, aisle.z - 2f);
            return new Vector3(aisle.x, y, gateZ + aisleWaitAfterGate);
        }

        private Vector3 ExitWaitPoint(float y)
        {
            Vector3 exitGate = simulator.wpExitGate.position;
            float gateZ = GateZ(GateController.GateType.Exit_Out, exitGate.z + 1f);
            return new Vector3(exitGate.x, y, gateZ + exitWaitBeforeGate);
        }

        private Vector3 SlotPosition(string slotId)
        {
            ParkingSlot s = _slots[slotId];
            return s.slotIndicatorRenderer != null ? s.slotIndicatorRenderer.transform.position : s.transform.position;
        }

        private static Vector3 Flat(Vector3 p, float y) { return new Vector3(p.x, y, p.z); }

        private GameObject Spawn(Vector3 pos, Vector3 forward)
        {
            GameObject go = Instantiate(carTemplate, pos, forward.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(forward.normalized) : carTemplate.transform.rotation);
            go.name = "SensorFlowCar_" + (++_carCounter);
            go.SetActive(true);
            return go;
        }

        private IEnumerator Move(GameObject car, Vector3 target)
        {
            while (car != null && Vector3.Distance(car.transform.position, target) > 0.05f)
            {
                Vector3 dir = (target - car.transform.position).normalized;
                if (dir != Vector3.zero)
                    car.transform.rotation = Quaternion.Slerp(car.transform.rotation, Quaternion.LookRotation(dir), Time.deltaTime * turnSpeed);
                if (Vector3.Angle(car.transform.forward, dir) < 25f)
                    car.transform.position = Vector3.MoveTowards(car.transform.position, target, Time.deltaTime * moveSpeed);
                yield return null;
            }
            if (car != null) car.transform.position = target;
        }

        private IEnumerator Reverse(GameObject car, Vector3 target)
        {
            float speed = moveSpeed * 0.7f;
            while (car != null && Vector3.Distance(car.transform.position, target) > 0.05f)
            {
                car.transform.position = Vector3.MoveTowards(car.transform.position, target, Time.deltaTime * speed);
                yield return null;
            }
            if (car != null) car.transform.position = target;
        }

        private void Log(string msg)
        {
            if (logEvents) Debug.Log("[SensorCarFlow] " + msg);
        }
    }
}
