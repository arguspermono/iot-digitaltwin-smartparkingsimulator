using UnityEngine;
using TMPro;

public class ParkingSlot : MonoBehaviour
{
    [Header("Identitas Slot (Harus sama dengan JSON, misal: A1)")]
    public string slotID;

    [Header("Referensi Visual 3D")]
    [Tooltip("Mesh lantai/garis petak parkir yang warnanya akan berubah")]
    public MeshRenderer slotIndicatorRenderer;

    [Tooltip("Mesh modul sensor di tiang (Sensor_A1, dst.) agar LED sensor ikut menyala")]
    public MeshRenderer sensorUnitRenderer;

    [Tooltip("Masukkan 1 atau beberapa model mobil yang sudah ditaruh di dalam slot ini (dalam kondisi nonaktif)")]
    public GameObject[] carModels;

    [Tooltip("Opsional: Teks 3D (World Space) di atas slot untuk menampilkan ID slot")]
    public TextMeshPro slotLabelText;

    [Header("Pengaturan Warna Status")]
    public Color availableColor = new Color(0.1f, 0.85f, 0.2f, 1f); // Hijau
    public Color occupiedColor = new Color(0.9f, 0.15f, 0.15f, 1f); // Merah

    public bool IsOccupied { get; private set; }

    private Material slotMaterialInstance;
    private Material sensorMaterialInstance;

    private void Awake()
    {
        if (slotIndicatorRenderer != null)
        {
            slotMaterialInstance = slotIndicatorRenderer.material;
        }

        if (sensorUnitRenderer != null)
        {
            sensorMaterialInstance = sensorUnitRenderer.material;
        }

        if (slotLabelText != null && !string.IsNullOrEmpty(slotID))
        {
            slotLabelText.text = slotID;
        }
    }

    private void Start()
    {
        SetOccupied(false);
    }

    public void SetOccupied(bool occupied)
    {
        IsOccupied = occupied;
        Color targetColor = IsOccupied ? occupiedColor : availableColor;

        // 1. Update warna petak parkir & modul sensor di tiang
        ApplyColorWithEmission(slotMaterialInstance, targetColor);
        ApplyColorWithEmission(sensorMaterialInstance, targetColor);

        // 2. Tampilkan / sembunyikan model mobil
        if (carModels != null && carModels.Length > 0)
        {
            for (int i = 0; i < carModels.Length; i++)
            {
                if (carModels[i] != null)
                    carModels[i].SetActive(false);
            }

            if (IsOccupied)
            {
                int randomIndex = UnityEngine.Random.Range(0, carModels.Length);
                if (carModels[randomIndex] != null)
                    carModels[randomIndex].SetActive(true);
            }
        }
    }

    private void ApplyColorWithEmission(Material mat, Color color)
    {
        if (mat == null) return;

        mat.color = color;
        if (mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", color * 0.4f);
        }
    }
}