using UnityEngine;

public class GateController : MonoBehaviour
{
    public enum GateType
    {
        Entry_In,
        Exit_Out
    }

    [Header("Tipe Palang Pintu")]
    public GateType gateType = GateType.Entry_In;

    [Header("Referensi Engsel Palang (Kosongkan jika dipasang langsung di Gate_Pivot)")]
    public Transform gatePivot;

    [Header("Visual Sensor Ultrasonik di Atap")]
    [Tooltip("Mesh Cube sensor yang menempel di bawah atap gerbang")]
    public MeshRenderer gateSensorRenderer;
    public Color idleColor = new Color(0.1f, 0.85f, 0.2f, 1f);     // Hijau (kosong)
    public Color detectedColor = new Color(0.9f, 0.15f, 0.15f, 1f); // Merah (ada mobil)

    [Header("Pengaturan Sudut Rotasi Servo")]
    public Vector3 closedLocalRotation = new Vector3(0f, 0f, 0f);
    public Vector3 openLocalRotation = new Vector3(0f, 0f, 85f);

    [Header("Kecepatan Gerak Servo")]
    public float smoothSpeed = 5f;

    [Header("Audio SFX")]
    public AudioSource gateAudioSource;
    public AudioClip gateOpenClip;
    [Tooltip("Lewati jeda sunyi di awal audio (dalam detik), misal 0.35")]
    public float audioStartOffset = 0.0f;

    public bool IsGateOpen { get; private set; }
    private Material sensorMatInstance;

    private void Awake()
    {
        if (gatePivot == null) gatePivot = transform;
        if (gateSensorRenderer != null)
        {
            sensorMatInstance = gateSensorRenderer.material;
        }
    }

    private void Start()
    {
        if (SensorReader.Instance != null)
        {
            if (gateType == GateType.Entry_In)
                SensorReader.Instance.OnGateInStatusChanged += SetGateState;
            else
                SensorReader.Instance.OnGateOutStatusChanged += SetGateState;
        }
        else
        {
            Debug.LogError("[GateController] SensorReader tidak ditemukan di Scene!");
        }

        gatePivot.localRotation = Quaternion.Euler(closedLocalRotation);
        UpdateSensorVisual(false);
    }

    private void OnDestroy()
    {
        if (SensorReader.Instance != null)
        {
            if (gateType == GateType.Entry_In)
                SensorReader.Instance.OnGateInStatusChanged -= SetGateState;
            else
                SensorReader.Instance.OnGateOutStatusChanged -= SetGateState;
        }
    }

    private void Update()
    {
        Quaternion targetRotation = Quaternion.Euler(IsGateOpen ? openLocalRotation : closedLocalRotation);
        gatePivot.localRotation = Quaternion.Slerp(gatePivot.localRotation, targetRotation, Time.deltaTime * smoothSpeed);

        // Hentikan SFX jika palang sudah menutup sempurna
        if (!IsGateOpen && gateAudioSource != null && gateAudioSource.isPlaying)
        {
            if (Quaternion.Angle(gatePivot.localRotation, Quaternion.Euler(closedLocalRotation)) < 1.0f)
            {
                gateAudioSource.Stop();
            }
        }
    }
    public void SetGateState(bool open)
    {
        if (!IsGateOpen && open && gateAudioSource != null && gateOpenClip != null)
        {
            gateAudioSource.clip = gateOpenClip;
            // Pastikan offset tidak melebihi durasi klip
            gateAudioSource.time = Mathf.Clamp(audioStartOffset, 0f, gateOpenClip.length - 0.05f);
            gateAudioSource.Play();
        }

        IsGateOpen = open;
        UpdateSensorVisual(open);
    }

    private void UpdateSensorVisual(bool carDetected)
    {
        if (sensorMatInstance == null) return;

        Color targetColor = carDetected ? detectedColor : idleColor;
        sensorMatInstance.color = targetColor;

        if (sensorMatInstance.HasProperty("_EmissionColor"))
        {
            sensorMatInstance.EnableKeyword("_EMISSION");
            sensorMatInstance.SetColor("_EmissionColor", targetColor * 0.4f);
        }
    }
}