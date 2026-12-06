# Open Interactive Share

Windows PC ekranini mahalliy Wi-Fi/LAN orqali Android asosidagi interaktiv monitoriga uzatadigan va monitor teginishlarini (sensor amallarini) Windows sichqonchasi harakatlariga qaytaradigan ikki qismli tizim.

> **Muhim:** real interaktiv monitor panelida (masalan, Papirus) sensorli boshqaruv sinalmagan. Windows EXE Windows 10/11 da ishga tushirilmagan. Barcha o'lchov va natijalar `docs/TEST_RESULTS.md` da aniq ko'rsatilgan; "emulator" va "real qurilma" natijalari aralashtirilmagan.

## Qisqa holat

| Qism | Holat |
|---|---|
| Windows PC klienti (WPF, .NET 10) | Release uchun kompilyatsiya va `win-x64` self-contained publish bajarildi. Windowsda ishga tushirish **NOT TESTED**. |
| Android monitor (Kotlin) | Debug APK qurildi, Android 17 (API 37) x86_64 emulatoriga o'rnatildi va ishga tushdi. Release APK qurildi, lekin **imzolanmagan**. |
| TLS pairing va video | Haqiqiy TCP/TLS loopback va emulator sinovida ishladi (sintetik JPEG kadrlar, real APK). |
| Sensorli boshqaruv | Emulatorda tap → chap klik, drag, long press → o'ng klik tasdiqlandi. Real Windows `SendInput` **NOT TESTED**. |
| **Sensor amali sessiyani uzmasligi** | Emulatorda nuqson reproduktsiya qilindi va tuzatildi: 27 ta muvaffaqiyatsiz input in'ektsiyasidan keyin ham sessiya `Streaming` qoldi (`docs/TEST_RESULTS.md` 2.11). |
| FPS/kechikish (emulator, real APK) | 1920×1080 da 30 FPS (~47 Mbit/s) va 60 FPS (~95 Mbit/s) chizildi; monitor qayta ishlashi 7–21 ms (30 FPS da); RTT 12 ms (loopback). |
| UDP discovery | Lokal UDP testi o'tdi. Haqiqiy Wi-Fi tarmog'ida **NOT TESTED**. |
| Unit va integratsiya testlari | Protokol 48/48, PC core 29/29, Kotlin JVM 35/35, loopback harness 6/6 — barchasi o'tdi. |
| Ulanish barqarorligi (real tarmoq uchun) | Bitta kechikkan heartbeat endi sessiyani uzmaydi; har bir urinish bosqichi (`connect`→`tls`→`pairing`→`awaiting_approval`→`starting`→`streaming`) jurnalga yoziladi. Real Wi-Fi'da **NOT TESTED**. |
| Real monitor hardware | **NOT TESTED** — qurilma mavjud emas (`docs/DEVICE_COMPATIBILITY.md`). |

## Tez boshlash

### 1. Monitorda APK ni o'rnatish

```bat
install_android.bat
```

Skript `dist\android\OpenInteractiveShare-monitor-debug.apk` ni tanlaydi, agar imzolangan release APK bo'lmasa. APK ni qo'lda ham o'rnatish mumkin:

```bat
adb install -r dist\android\OpenInteractiveShare-monitor-debug.apk
adb shell am start -n uz.openinteractive.share/.MainActivity
```

Release APK imzolanmagan (`...-release-unsigned.apk`) va uni o'rnatib bo'lmaydi; imzolash
uchun `docs/BUILD_AND_INSTALL.md` 4.4-bo'limiga qarang. Fayl SHA-256 qiymatlari
`docs/TEST_RESULTS.md` da.

Monitor ilovasi ochilgach 6 xonali kodni va 120 soniyalik taymerni ko'rsatadi. Kod tugasa yoki xato urinishlar ko'p bo'lsa, **Yangi kod** tugmasidan foydalaning.

### 2. Windows PC klientini ishga tushirish

```bat
run_pc.bat
```

Yoki to'g'ridan-to'g'ri:

```text
dist\pc\OpenInteractiveShare.exe
```

1. **Qidirish** tugmasi bilan LANdagi monitorlarni toping yoki IP manzilni qo'lda kiriting.
2. Monitor ekranidagi 6 xonali kodni kiriting.
3. **Ulanish** ni bosing.
4. Monitor ekranida chiqqan tasdiqlash oynasida **Qabul qilish** ni bosing.
5. Ekran uzatiladi; monitor teginishlari Windows sichqonchasini boshqaradi.
6. **Uzish** tugmasi har ikki tomonda mavjud. Uzilishda bosilgan sichqoncha tugmalari bo'shatiladi.

### 3. Qo'lda ulanish (discovery ishlamasa)

PC oynasida monitorning IP manzilini va `47821` portini kiriting. Monitor va PC bir xil Wi-Fi/LAN tarmog'ida bo'lishi kerak. Guest Wi-Fi yoki "AP isolation" rejimi qurilmalar orasidagi aloqani to'sishi mumkin.

## Tarmoq va portlar

| Port | Protokol | Tomon | Maqsad |
|---|---|---|---|
| 47820/UDP | UDP broadcast | Android tinglaydi, PC yuboradi | Monitorlarni topish (nonce bilan) |
| 47821/TCP | TLS 1.2/1.3 | Android server, PC chiquvchi mijoz | Video, pairing va sensorli boshqaruv |

Windowsda **kiruvchi port ochilmaydi**. PC faqat Android monitorning TLS serveriga chiquvchi ulanish ochadi. Discovery uchun Windows'dan UDP broadcast chiqadi; monitor UDP 47820 ni tinglaydi.

## Xavfsizlik va maxfiylik

- Kod `SecureRandom`/CSPRNG bilan yaratiladi, 120 soniya amal qiladi, bir marta ishlatiladi.
- 5 ta xato urinishdan keyin 30 soniya bloklash va yangi kod.
- Kodning o'zi yetarli emas: monitor foydalanuvchisi **Qabul qilish** ni bosishi shart.
- Video va boshqaruv TLS 1.2/1.3 orqali shifrlanadi.
- Android har safar yangi o'z-o'zini imzolagan ECDSA P-256 sertifikat yaratadi. PC discovery javobidagi SHA-256 barmoq izini tekshiradi (mavjud bo'lsa); qo'lda ulanishda trust-on-first-use qo'llanadi va barmoq izi ko'rsatiladi.
- Sessiya tokeni, kod va maxfiy kalitlar loglarga yozilmaydi.
- Ekran kadrlari faqat xotirada qayta ishlanadi: diskka yozilmaydi, bulutga yuborilmaydi, recording funksiyasi yo'q.
- Windows administrator huquqi talab qilinmaydi (`asInvoker`, PerMonitorV2 DPI).

Batafsil tahdid modeli: `docs/PROTOCOL.md`.

## Build

Talablar: Windows 10/11 x64, .NET 10 SDK, JDK 17+, Android SDK Platform 36, Build-Tools 36.x, Platform-Tools.

```bat
check_environment.bat
build_all.bat
```

Alohida:

```bat
build_pc.bat
build_android.bat
```

Linuxda ham PC loyihasini cross-publish qilish mumkin:

```bash
export PATH="$HOME/.dotnet:$PATH"
dotnet publish src/pc-client/OpenInteractiveShare.Pc/OpenInteractiveShare.Pc.csproj \
  -c Release -r win-x64 --self-contained true -o dist/pc
```

`build_pc.bat` natijasi — **self-contained publish papkasi**, bitta faylli EXE emas va installer emas. Papkada runtime ham bor; Windowsda .NET 10 Desktop Runtime o'rnatish shart emas. Hajmi taxminan 170–180 MB.

Android release signing ixtiyoriy muhit o'zgaruvchilari bilan:

```bat
set OIS_KEYSTORE=C:\keys\openinteractive.jks
set OIS_KEYSTORE_PASSWORD=...
set OIS_KEY_ALIAS=...
set OIS_KEY_PASSWORD=...
build_android.bat
```

Ular berilmasa, `assembleRelease` **imzolanmagan** APK beradi. Uni telefon/planshetga o'rnatib bo'lmaydi. Debug APK faqat sinov uchun debug kaliti bilan imzolangan; uni production release deb atash mumkin emas.

## Testlar

```bat
test_all.bat
```

Oxirgi natijalar: protokol 48/48, PC core 29/29, Kotlin 35/35, loopback harness 6/6.
To'liq jadval, o'lchovlar va cheklovlar: [`docs/TEST_RESULTS.md`](docs/TEST_RESULTS.md).

Qo'lda:

```bash
dotnet test tests/protocol-tests/OpenInteractiveShare.Protocol.Tests/OpenInteractiveShare.Protocol.Tests.csproj -c Release
dotnet test tests/pc-tests/OpenInteractiveShare.Pc.Core.Tests/OpenInteractiveShare.Pc.Core.Tests.csproj -c Release
dotnet run --project tests/integration/OpenInteractiveShare.TestHarness/OpenInteractiveShare.TestHarness.csproj -c Release
cd src/android-monitor && ./gradlew :app:testDebugUnitTest --no-daemon --console=plain
```

Emulator E2E drayveri (real APK + real teginish, Linux): monitorning o'z diagnostikasi
`adb logcat -s OIS-Stats:I` orqali o'qiladi.

```bash
tests/integration/emulator-e2e.sh                       # tap, drag, long-press
tests/integration/emulator-e2e.sh --fail-input          # SendInput rad etilgan holat
tests/integration/emulator-e2e.sh --fps 60 --jpeg tests/integration/OpenInteractiveShare.EmulatorProbe/fixtures/frame-1920x1080.jpg
```

Emulator E2E probe (sintetik JPEG, real APK, ADB orqali teginish):

```bash
adb forward tcp:47821 tcp:47821
dotnet run --project tests/integration/OpenInteractiveShare.EmulatorProbe/OpenInteractiveShare.EmulatorProbe.csproj -c Release -- \
  --code 123456 --seconds 120
```

Probe monitor ekranidagi kodni bilishi kerak; tasdiqlashni foydalanuvchi yoki ADB bilan bosadi.

## Loyiha tuzilishi

```text
OpenInteractiveShare/
  src/
    pc-client/
      OpenInteractiveShare.Pc/          WPF UI, capture, discovery, SendInput
      OpenInteractiveShare.Pc.Core/     TLS client, input policy, queues, discovery
    android-monitor/app/                Kotlin monitor: session/, ui/, net/, protocol/
    shared-protocol/                    kanonik wire protokol
  tests/
    protocol-tests/                     xUnit protokol testlari
    pc-tests/                           xUnit PC core + real TLS peery
    integration/                        loopback harness, emulator probe, E2E drayveri
  docs/
  scripts/installer/                    Inno Setup skripti (kompilyatsiya qilinmagan)
  dist/pc/                              Windows publish natijasi
  dist/android/                         APK natijalari
```

## Hujjatlar

- [Arxitektura](docs/ARCHITECTURE.md)
- [Protokol spetsifikatsiyasi](docs/PROTOCOL.md)
- [Build va o'rnatish](docs/BUILD_AND_INSTALL.md)
- [Muammolarni bartaraf etish](docs/TROUBLESHOOTING.md)
- [Qurilma mosligi](docs/DEVICE_COMPATIBILITY.md)
- [Test natijalari](docs/TEST_RESULTS.md)

## Ma'lum cheklovlar

- Real Android interaktiv monitor paneli (Papirus va boshqalar) bilan moslik sinalmagan;
  qurilma nomi ulanish mantiqiga ta'sir qilmaydi.
- Windows GDI capture va `SendInput` faqat kompilyatsiya qilindi; Windowsda ishga tushirilmagan.
  `SendInput` rad etilishi holati (UIPI, administrator oynasi) emulatorda **simulyatsiya** qilindi.
- Ikki marta teginish (double-click) uchun maxsus deteksiya yo'q: ikki marta tap ikki marta
  `click` yuboradi; Windows ularni odatda double-click deb qabul qiladi, lekin bu tekshirilmagan.
- MJPEG yangi kodlash usuli emas: sifat va tarmoq yuklamasi H.264/WebRTC'dan yomonroq. LAN uchun soddalik va bog'liqliklarni kamaytirish uchun tanlandi.
- 60 FPS rejimi emulatorda o'lchandi (58–60 FPS, 1920×1080, ~95 Mbit/s); real PC capture va
  real Wi-Fi uchun o'lchanmagan.
- PC tomonidagi capture/kodlash vaqti hamda CPU/RAM profili o'lchanmagan (Windows host yo'q).
- Avtomatik qayta ulanish **ataylab yo'q**: har sessiya yangi kod va yangi tasdiqlashni talab
  qiladi (uzilishdan keyin monitor yangi kod yaratadi).
- Release APK imzolanmagan; production tarqatish uchun o'z kalitingiz bilan imzolang.
- Inno Setup installer skripti mavjud, lekin Inno Setup o'rnatilmagani uchun installer **qurilmagan**.
- Windows BAT skriptlari Windows muhitida ishga tushirilmagan.
- Interfeys tili — **o'zbek (lotin)**; matnlar resurslarda: Android uchun
  `res/values/strings.xml`, PC uchun `Localization/Strings.resx`. Boshqa til qo'shish uchun
  resurs fayli yetarli, kod o'zgarmaydi.
