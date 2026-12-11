# IoT Digital Twin Smart Parking Simulator

Aplikasi simulasi **Digital Twin Smart Parking** berbasis **Unity 3D** yang memvisualisasikan area parkir (Blok A & Blok B), pergerakan palang gerbang otomatis (*Gate In* & *Gate Out*), serta dashboard monitoring real-time bergaya modern (*Dark Mode*).

## Fitur Utama

- **Simulasi & Monitoring Area Parkir 3D**: Visualisasi 10 slot parkir (`A1–A5` dan `B1–B5`) beserta status ketersediaan (*Available / Occupied*) secara real-time.
- **Kontrol Gerbang (*Gate In & Gate Out*)**: Animasi palang gerbang otomatis berdasarkan deteksi kendaraan/sensor.
- **Dashboard HUD (*SidebarRight*)**: Menampilkan jam real-time, persentase kapasitas parkir, jumlah slot tersedia/terisi/total, status gerbang, mini-map slot, dan log aktivitas.
- **Camera Preset & Auto Tour (`CameraBar`)**: Perpindahan kamera halus ke sudut pandang *Default*, *Overview*, *Gate In*, *Area Parkir*, *Gate Out*, serta mode *Auto Tour* otomatis setiap 4 detik.
- **World-Space 3D Floating Tooltips**: Label status melayang di atas *Gate In*, *Gate Out*, *Blok A*, dan *Blok B* yang selalu menghadap ke kamera.

## Struktur Folder Penting

- `Assets/Scenes/ParkingScene.unity` — Scene utama simulasi Smart Parking.
- `Assets/Scripts/` — Script inti simulasi (`ParkingController.cs`, `ParkingSlot.cs`, `GateController.cs`, `SensorReader.cs`, `ParkingTrafficSimulator.cs`, `DashboardExtraUI.cs`, `WifiGateBridge.cs`).
- `Assets/Scripts/Addons/` — Script tambahan UI & Digital Twin (`CameraPresetController.cs`, `BillboardTooltip.cs`, `DynamicTooltipUpdater.cs`, dll.).

## Tahapan Menjalankan Project

1. **Clone Repository**
   ```bash
   git clone https://github.com/arguspermono/iot-digitaltwin-smartparkingsimulator.git
   ```
2. **Buka di Unity**
   - Buka **Unity Hub**, klik **Add** / **Open**, lalu pilih folder project `iot-digitaltwin-smartparkingsimulator`.
   - Buka project menggunakan **Unity Editor** (tunggu proses import *Library* selesai pada pembukaan pertama).
3. **Buka Scene Utama**
   - Di jendela **Project**, buka `Assets/Scenes/ParkingScene.unity`.
4. **Jalankan Simulasi**
   - Tekan tombol **Play** pada Unity Editor.
   - Gunakan panel **CameraBar** di bagian bawah tengah layar (`Overview`, `Gate In`, `Area Parkir`, `Gate Out`, `Auto Tour`) untuk berpindah sudut pandang kamera.
   - Pantau status slot, gerbang, dan log aktivitas pada panel **SidebarRight** di sisi kanan layar serta tooltip 3D di atas area parkir.
