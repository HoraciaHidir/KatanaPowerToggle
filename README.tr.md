🇬🇧 [English](README.md) | 🇹🇷 **Türkçe**

<p align="center">
  <img src="assets/logo.png" width="96" alt="Katana Power Toggle Logosu" />
</p>

<h1 align="center">Katana Power Toggle</h1>

<p align="center">
  NVIDIA Optimus destekli Windows oyun dizüstü bilgisayarları için (MSI Katana GF66 üzerinde geliştirilip test edilmiştir) ekran parlaklığına hiç dokunmadan Pil ve Priz güç modları arasında temiz geçiş sağlayan hafif, sıfır bağımlılıklı yardımcı program.
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue.svg" alt="MIT Lisansı" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?logo=windows&logoColor=white" alt="Windows 10/11 x64" />
  <img src="https://img.shields.io/badge/.NET%20Framework-4.x-512BD4?logo=dotnet&logoColor=white" alt=".NET Framework 4.x" />
  <img src="https://img.shields.io/badge/Dependencies-Zero-success" alt="Sıfır Bağımlılık" />
  <img src="https://img.shields.io/badge/Tests-SelfTest%20Passing-brightgreen" alt="SelfTest" />
</p>

---

## Mimari

```mermaid
flowchart LR
    UI["MainForm / System Tray / AutoSwitchCoordinator"] --> Display["DisplayManager (Win32 EnumDisplaySettings / ChangeDisplaySettingsEx)"]
    UI --> GPU["GpuManager (cfgmgr32.dll + pnputil.exe + Windows Servisleri)"]
    UI --> Proc["ProcessManager (WMI Süreç Ağacı + Explorer COM ShellExecute + UWP AUMID)"]
    Proc --> Sess["SessionStore (closed_apps_session.json + katana_power.log)"]
    UI --> Tel["PowerTelemetry (WMI BatteryStatus / Voltaj + D0/D3/Devre Dışı Okuma)"]
```

---

## Öne Çıkan Özellikler

- **İki Tuşlu Güç Modu Geçişi & Kapananları Geri Açma:**
  - **ŞARJ ALETİ YOK (Pil Modu):** Ekran yenileme hızını yapılandırılan pil Hz değerine (varsayılan `60 Hz`) düşürür, NVIDIA harici GPU'yu Aygıt Yöneticisi (`pnputil`) üzerinden devre dışı bırakır, otomatik yeniden başlayan yardımcı servisleri (`NvContainerLocalSystem`, `MSI_Companion_Service`) duraklatır, kapatılan kullanıcı uygulamalarını `closed_apps_session.json` + `katana_power.log` dosyalarına kaydedip arka plandaki ağır uygulamaları temizler (Chrome sekmelerini korumak için önce nazik pencere kapatma dener).
  - **ŞARJ ALETİ VAR (Priz Modu):** Ekran yenileme hızını yapılandırılan priz Hz değerine (varsayılan `144 Hz`) geri getirir, NVIDIA harici GPU'yu etkinleştirir, durdurulan servisleri başlatır ve pil modunda kapatılan tüm uygulamaları (artı yapılandırılan varsayılanları) Explorer COM (`IShellDispatch2.ShellExecute`) üzerinden **yükseltilmemiş (unelevated)** standart masaüstü yetkisiyle geri açar (`GetApplicationUserModelId` ile çözülen Microsoft Store/UWP uygulamaları dahil).
- **Dinamik Donanım Algılama:** NVIDIA harici GPU'yu (`PCI\VEN_10DE*`) otomatik algılar ve kısa model adını canlı olarak arayüzde gösterir.
- **İsteğe Bağlı Otomatik Mod (`Otomatik Mod`):**
  - Pencerenin üst kısmından veya Sistem Tepsisi (`NotifyIcon`) menüsünden açılıp kapatılabilir.
  - Priz takma/çıkarma olaylarını (`SystemEvents.PowerModeChanged` + WMI yoklama) **2 saniyelik debounce** ile izler; anlık kablo temassızlıklarını yoksayar.
  - Tercihi `config.json` içine kalıcı olarak kaydeder.
- **Parlaklığa Dokunmaz:** `WmiMonitorBrightness` ayarını hiçbir zaman değiştirmez.
- **Süreç Ağacı Koruması:** Tanımlı kritik süreçleri (`ProtectedProcesses`) ve korunan ata süreçlerin (`ProtectedAncestors`) tüm alt süreç ağacını (ör. IDE/ajan süreçleri ve alt dil sunucuları) sonlandırmadan korur.
- **GPU Uyandırmayan 2 Satırlı Canlı Telemetri:** `nvidia-smi` ile GPU'yu uyandırmak yerine doğrudan `cfgmgr32.dll` (`DEVPKEY_Device_PowerData`) ve WMI üzerinden pil yüzdesi, **canlı pil voltajı (`V`)**, güç (`↑/↓ W`), kalan/tam kapasite (`Wh`), tahmini süre / pil sağlığı, Hz, bekleyen uygulama sayısı ve GPU güç durumunu (`D0` / `D3` / `Devre Dışı`) gösterir.
- **Sıfır Harici Bağımlılık:** Saf GDI+ `.NET Framework 4.x` WinForms (~233 KB tek `.exe`, ~10–15 MB RAM, sıfır GPU hızlandırma yükü).

---

## Gereksinimler

- **Windows 10 / 11 (x64)**
- Windows ile hazır gelen **`.NET Framework 4.x`** (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`)
- `pnputil` ve Windows servis kontrolü için standart UAC istemiyle **Yönetici (Administrator)** yetkisi (`app.manifest` → `requireAdministrator`)

---

## Derleme ve Test

Repoyu klonladıktan sonra kök dizinde PowerShell üzerinden çalıştırın:

```powershell
# İsteğe bağlı: assets\logo.png ve çok boyutlu assets\app.ico dosyalarını yeniden üret
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\make-icon.ps1

# KatanaPowerToggle.exe ve tests\SelfTest.exe dosyalarını derle
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# Otomatik doğrulama test paketini çalıştır
.\tests\SelfTest.exe
```

---

## Yapılandırma (`config.json`)

`KatanaPowerToggle.exe` ilk açılışta kendi yanında `config.json` dosyasını oluşturur (git tarafından yoksayılır). İsterseniz `config.example.json` dosyasını `config.json` olarak kopyalayıp özelleştirebilirsiniz:

| Anahtar | Açıklama |
| :--- | :--- |
| `BatteryRefreshRate` / `AcRefreshRate` | Pil ve Priz modlarında hedeflenen ekran yenileme hızları (varsayılan `60` / `144`). |
| `AutoSwitchEnabled` / `AutoSwitchDebounceSeconds` | Otomatik Mod açılış durumu ve priz değişim bekleme süresi (varsayılan `false` / `2` sn). |
| `GpuInstanceId` | İlk NVIDIA `PCI\VEN_10DE*` ekran bağdaştırıcısını otomatik bulması için `""` bırakın veya özel PnP Instance ID girin. |
| `ServicesToPauseOnBattery` | Pil modunda duraklatılıp prizde yeniden başlatılacak Windows servis adları. |
| `KillProcesses` & `KillPythonScriptsMatching` | Pil modunda kapatılacak arka plan uygulamaları ve komut satırına göre eşleşen Python betikleri. |
| `SkipAutoRelaunchProcesses` | Servislerce otomatik açılan ve `closed_apps_session.json` geri açma listesine eklenmeyecek yardımcı süreçler. |
| `ProtectedProcesses` & `ProtectedAncestors` | Kendisi ve tüm alt süreçleri hiçbir zaman kapatılmayacak süreçler. |
| `AppsToRelaunchOnAc` | Priz moduna dönüldüğünde `closed_apps_session.json` ile birleştirilerek her zaman açılması istenecek ek uygulamalar. |

### Çalışma Zamanı Yerel Dosyaları (Git Tarafından Yoksayılır)
Çalışırken `KatanaPowerToggle.exe` kendi yanında yalnızca şu yerel durum dosyalarını tutar:
- `config.json` — aktif kullanıcı ayarları (ilk açılışta oluşturulur)
- `closed_apps_session.json` — Pil modunda kapatılıp Priz modunda yeniden açılacak uygulama kuyruğu
- `katana_power.log` — yerel oturum, temizleme ve geri açma günlüğü

---

## Proje Dizin Yapısı

```text
KatanaPowerToggle/
├── .github/                  # Issue ve PR şablonları
├── assets/                   # Gömülü PNG logo ve çok çözünürlüklü app.ico
├── scripts/make-icon.ps1     # assets/logo.png ve assets/app.ico üretici betik
├── tests/SelfTest.cs         # Otomatik birim ve taşınabilirlik doğrulama testleri
├── AutoSwitchPolicy.cs       # Debounce destekli Priz/Pil otomatik geçiş koordinatörü
├── Config.cs                 # JSON ayar yükleyici, biçimlendirici ve güvenlik varsayılanları
├── DisplayManager.cs         # Win32 EnumDisplaySettings / ChangeDisplaySettingsEx
├── GpuManager.cs             # GPU uyandırmayan cfgmgr32 güç durumu okuyucu ve pnputil sarmalayıcı
├── MainForm.cs               # WinForms ana pencere, sistem tepsisi ve canlı telemetri
├── PowerTelemetry.cs         # WMI pil, voltaj, watt tüketimi ve GPU durum okuyucusu
├── ProcessManager.cs         # Korunan süreç ağacı planlayıcısı, UWP AUMID ve yükseltilmemiş geri açma
├── Program.cs                # STA giriş noktası ve tek örnek (single-instance) mutex
├── SessionStore.cs           # Kapatılan uygulama oturum deposu ve eylem günlüğü
├── app.manifest              # UAC requireAdministrator bildirimi
├── build.ps1                 # Sıfır bağımlılıklı .NET 4.x derleme betiği (/warnaserror+)
└── config.example.json       # Örnek yapılandırma şablonu
```

---

## Katkı ve Güvenlik

- Katkıda bulunmak ve yerel test kurallarını görmek için [CONTRIBUTING.md](CONTRIBUTING.md) dosyasına göz atabilirsiniz.
- UAC yetki kapsamı ve güvenlik politikası için [SECURITY.md](SECURITY.md) dosyasını inceleyin.

## Lisans

Bu proje [MIT Lisansı](LICENSE) altında lisanslanmıştır.
