# Test natijalari — Open Interactive Share

> Bu hujjatda faqat **haqiqatda bajarilgan** testlar va o'lchovlar keltirilgan. Har bir
> natija yonida uning sharti (emulator, loopback, sintetik kadr) ko'rsatilgan.
> Windows EXE, real Windows host, real Wi-Fi router va real interaktiv monitor paneli
> **sinalmagan** — ular `NOT TESTED` deb belgilangan. "Build o'tdi" degani "ishlaydi" degani
> emas, va "ulanish o'rnatildi" degani "ekran uzatish ishlaydi" degani emas.
>
> Oxirgi yangilanish: stabilizatsiya, optimizatsiya va real-qurilma ulanish mustahkamlanishi
> bosqichlaridan keyin (2.11–2.17 bo'limlar).

## 1. Test muhiti

| Parametr | Qiymat |
|---|---|
| Host OS | Linux (Ubuntu), kernel 7.0.0.38 |
| .NET SDK | 10.0.402 |
| Java | OpenJDK 17.0.20.1 |
| Gradle | 8.14.3 (wrapper) |
| Android SDK Platform | 36 |
| Emulator | 37.2.12.0 |
| AVD | `Medium_Phone_API_37.0` (Android 17 / API 37, x86_64) |
| Emulator ekrani | 1080×2400 (portret), sessiya paytida mantiqiy 2400×1080 (landshaft) |
| Test sanasi | 2026-10-24 … 2026-10-25 |

Windows 10/11, real Wi-Fi router, real interaktiv monitor va real `SendInput` **mavjud emas**.

## 2. Bajarilgan komandalar va natijalar

### 2.1 Butun solution build

```bash
export PATH="$HOME/.dotnet:$PATH"
dotnet build OpenInteractiveShare.slnx -c Release --nologo
```

**Natija:** exit code `0`; `Build succeeded. 0 Warning(s), 0 Error(s)`.

### 2.2 Protokol unit testlari (xUnit)

```bash
dotnet test tests/protocol-tests/OpenInteractiveShare.Protocol.Tests/… -c Release --nologo
```

**Natija:** `Passed! - Failed: 0, Passed: 48, Skipped: 0, Total: 48`.

### 2.3 PC core testlari (real TLS peer bilan)

```bash
dotnet test tests/pc-tests/OpenInteractiveShare.Pc.Core.Tests/… -c Release --nologo
```

**Natija:** `Passed! - Failed: 0, Passed: 29, Skipped: 0, Total: 29` (avval 21; yangi testlar:
2.11 kritik nuqson regressiyasi, 2.15 liveness/bosqich testlari va navbat/buzuq-kadr testlari).

### 2.4 Android JVM unit testlari

```bash
cd src/android-monitor
./gradlew :app:testDebugUnitTest --no-daemon --console=plain
```

**Natija:** `BUILD SUCCESSFUL`; XML hisobot bo'yicha `tests=35 failures=0 errors=0`
(avval 22; yangi: `SessionStateMachineTest` 8 ta, `LatestFrameSlotTest` 5 ta).

| Suite | Testlar | Natija |
|---|---|---|
| `SessionStateMachineTest` | 8 (holat o'tishlari, dublikat/konflikt holatlar) | PASSED |
| `LatestFrameSlotTest` | 5 (eng yangi kadr siyosati) | PASSED |
| `PairingManagerTest` | 7 | PASSED |
| `TouchTrackerTest` | 7 | PASSED |
| `VideoGeometryTest` | 4 | PASSED |
| `TlsIdentityTest` | 4 | PASSED |

### 2.5 Loopback integratsiya harness'i

```bash
dotnet run --project tests/integration/OpenInteractiveShare.TestHarness/… -c Release
```

**Natija:** `NATIJA: PASSED — barcha loopback stsenariylari muvaffaqiyatli.`

| # | Stsenariy | Natija |
|---|---|---|
| 1 | Qabul qilingan pairing + video + sensorli kirish (19 tekshiruv) | PASSED |
| 2 | Noto'g'ri kod rad etiladi | PASSED |
| 3 | TLS barmoq izi mos emasligi rad etiladi | PASSED |
| 4 | Uzilishda bosilgan tugma bo'shatiladi | PASSED |
| 5 | **Sensor amali qo'llanmasa ham sessiya davom etadi** (8 tekshiruv) | PASSED |
| 6 | Qayta ulanish yangi sessiya ochadi | PASSED |

### 2.6 Android APK build

```bash
cd src/android-monitor
./gradlew :app:assembleDebug :app:assembleRelease --no-daemon --console=plain
```

**Natija:** `BUILD SUCCESSFUL`. Debug APK `dist/android/OpenInteractiveShare-monitor-debug.apk`
ga nusxalanadi (emulatorga o'rnatilgan va sinangan). Release APK imzosiz.

### 2.7 Emulator E2E drayveri (real APK + real TLS + real teginish)

```bash
tests/integration/emulator-e2e.sh [--fail-input] [--fps N] [--jpeg PATH] [--seconds N]
```

Skript: APK ni qayta ishga tushiradi → ekrandan 6 xonali kodni o'qiydi (`uiautomator`) →
`EmulatorProbe` ni ishga tushiradi → tasdiqlashni ADB orqali bosadi → **haqiqiy teginish
hodisalarini** yuboradi (`input tap/swipe`) → monitorning o'z diagnostikasini logcatdan
o'qiydi → sessiya uzilgan/uzilmaganini va crash/ANR yo'qligini tekshiradi.

Muvaffaqiyat mezoni: `click`, drag (`up`) va `rightclick` yetib borishi, sessiya
`Streaming` bo'lib qolishi, logcatda `FATAL EXCEPTION`/`ANR` bo'lmasligi.

### 2.8 O'lchov: FPS va kadr kechikishi (real APK)

Shart: 1920×1080 sintetik JPEG, kirish 30 FPS, 20 s sessiya, transport — TLS 1.3 (loopback
+ `adb forward`). Monitorning o'z hisoboti (`adb logcat -s OIS-Stats:I`):

```text
fps=29.9 mbps=47.6 size=1920x1080 transportAgeMs=2 renderMs=10 received=247 replaced=0
       failed=0 badFrames=0 inputFails=0 protocol=TLSv1.3
PROBE … GESTURES click=True dragUp=True rightClick=True inputs=28 framesSent=267
        droppedFrames=0 rttMs=7 rejectedInputs=0 sessionState=Streaming ended=False
SESSION_ENDED error=False reason=user_disconnect detail=-
```

| Ko'rsatkich | Qiymat | Shart |
|---|---|---|
| Render qilingan FPS | 29.5–30.2 | 1920×1080, kirish 30 FPS |
| Bitrate | ~47.5 Mbit/s | shu sessiya |
| Tarmoq/encode kechikishi (`transportAgeMs`) | 1–9 ms | nisbiy o'lchov (2.9 ga qarang) |
| Monitor qayta ishlashi (`renderMs`) | 7–21 ms | navbat + dekod + asosiy oqim |
| RTT (`ping`/`pong`) | 12 ms | loopback, **Wi-Fi emas** |
| Tashlangan kadr (`droppedFrames`) | 0 | shu sessiya |
| Radar etilgan input | 0 | shu sessiya |

### 2.9 Kechikishni o'lchash usuli (halol izoh)

- `renderMs` — monitorning **o'z soati** bilan: kadr socketdan o'qilgan paytdan ekranga
  chizilgunga qadar (navbat + dekod + asosiy oqim). Bu aniq qiymat, soatlar sinxron
  bo'lishini talab qilmaydi.
- `transportAgeMs` — PC `timestampMs` (epoch) bilan monitor soati orasidagi farqdan
  **sessiyadagi eng kichik qiymat** ayirib hisoblanadi (bir tomonlama kechikishni baholash).
  Soat farqi doimiy qo'shimcha bo'lgani uchun ayirish uni olib tashlaydi; natijada qiymat
  "eng yaxshi holatga nisbatan" kechikishni ko'rsatadi (taxminiy, ±bir tomonlama kechikish).
  PC ↔ emulator soatlari farqi bu o'lchovda ~338 ms edi — shu sababli xom farq emas, minimum
  filtr ishlatiladi.
- PC tomonidagi **capture + JPEG kodlash** vaqti bu muhitda o'lchanmagan (Windows host yo'q);
  PC klientining diagnostikasi `Kadr o'lchami`, `Yuborilgan/tushirilgan`, `RTT`, navbat va
  sensor amali vaqtini ko'rsatadi (`NOT TESTED`, 3-bo'limga qarang).

### 2.10 Uzoq muddatli barqarorlik (real APK, 45 s)

Sessiya davomida 20 marta qo'shimcha sensor amali (tap + drag) yuborildi:

```text
GESTURES click=True dragUp=True rightClick=True inputs=107 applyFailures=0
         sessionState=Streaming ended=False
OIS-Stats: fps=30.0 mbps=47.7 transportAgeMs=2 renderMs=9 … (45 s davomida o'zgarmadi)
```

- FPS pasaymadi (30.0 dan 30.0), navbat o'smadi (`renderMs` 8–15 ms oralig'ida qoldi).
- Sessiya faqat **ataylab** uzilganda tugadi (`reason=Foydalanuvchi ulanishni uzdi`).
- logcatda `FATAL EXCEPTION` va `ANR` yo'q.

### 2.11 KRITIK NUQSON: sensor amali sessiyani uzib qo'yardi

**Avval (nuqson reproduktsiyasi, `--fail-input`).** Sensor amalini lokal qo'llash muvaffaqiyatsiz
bo'lsa (Windows `SendInput` ni rad etganda — UIPI, faol administrator oynasi, bloklangan
sessiya), PC `InputReceived` istisnosini qayta tashlardi va `SecureSessionClient` butun
sessiyani yopardi:

```text
INPUT_APPLY_FAILED Win32Exception: SendInput was denied (simulated).
SESSION_ENDED error=True reason=Kirish ma'lumotini qo'llashda xatolik.
GESTURES click=False dragUp=False rightClick=False inputs=1 sessionState=Failed ended=True
```

Monitor tomonida: `Sessiya tugadi: Aloqa yopildi`, yangi kod talab qilindi.

**Sabab zanjiri (aniqlangan):**
`WindowsMouseSink.SendInput` → xato → `RemoteInputController.Handle` istisnosi →
`MainWindow.Session_InputReceived` (`throw`) → `SecureSessionClient.ReaderLoopAsync`
`catch` → `EndSession(...)` → TLS yopiladi → monitor sessiyani tugatadi.

**Tuzatishdan keyin (bir xil stsenariy, `--fail-input`):**

```text
INPUT_APPLY_FAILED Win32Exception: SendInput was denied (simulated).
INPUT_APPLY_REPORTED type=move error=Win32Exception -> session kept alive
…
GESTURES click=True dragUp=True rightClick=True inputs=27 applyFailures=27
         sessionState=Streaming ended=False
SESSION_ENDED error=False reason=Foydalanuvchi ulanishni uzdi.
```

27 ta sensor amali bajarilmadi (simulyatsiya), lekin **sessiya uzilmadi**, video davom etdi
va keyingi sensor amallar ham yetib bordi.

### 2.12 Regressiya: sensor amallari sessiyani uzmasligi

| Tekshiruv | Natija |
|---|---|
| Tap → `click` yetib boradi | PASSED (emulator, real APK) |
| Drag → `down`/`move…`/`up` yetib boradi | PASSED |
| Uzoq bosish → `rightclick` yetib boradi | PASSED |
| Uzluksiz takroriy amallar (40+ amal, 45 s) | PASSED |
| Qo'llash xatosi sessiyani uzmaydi (27 xato) | PASSED |
| Bosilgan tugma qolmaydi (`ReleaseAll`) | PASSED (harness + unit) |
| Duplikat/replay input sessiyani uzmaydi | PASSED (unit, 25 takroriy hodisa) |
| Ataylab uzish ishlaydi (`Uzish`) | PASSED |
| Haqiqiy uzilish aniqlanadi (heartbeat/EOF) | PASSED (unit + harness) |

### 2.13 Optimizatsiya: kadr navbati siyosati (o'lchangan, bir xil qurilma)

Monitor dekoderi ilgari "band bo'lsa tashla" siyosatida edi: dekod band bo'lganda kelgan
**har bir** kadr yo'qolardi. Yangi siyosat bitta "eng yangi kadr" slotini saqlaydi
(kutayotgan kadr yangisiga almashtiriladi, navbat o'smaydi).

Kirish 60 FPS, TLS 1.3, 20 s; qurilma va fixture bir xil:

| Fixture | Siyosat | Render FPS (o'lchangan) | Sekundiga almashtirilgan | Tarmoq/encode kechikishi |
|---|---|---|---|---|
| 1920×1080 | eski: band bo'lsa tashla | 41.3–54.1 (~47) | 94–140 | 1–7 ms |
| 1920×1080 | yangi: eng yangi kadr | **58.5–60.5 (~59)** | 3–5 | 2–7 ms |
| 2400×1080 | eski: band bo'lsa tashla | 32.8–41.1 (~38) | 128–217 | 2–4 ms |
| 2400×1080 | yangi: eng yangi kadr | **53.3–56.3 (~55)** | 34–56 | 1–10 ms |

- 1080p da **+25%** render FPS, 2400×1080 da **+44%** — bir xil tarmoq yuklamasida.
- Bekor qilingan kadrlar soni ~100/s dan ~5/s ga tushdi (tarmoq endi behuda kadr
  tashimaydi).
- Monitor qayta ishlash kechikishi biroz oshadi (14–21 ms → 21–55 ms), chunki dekoder endi
  doim eng yangi kadrni ishlaydi; navbat o'smagani uchun bu o'sish **chegaralangan**.
- Mahsulotning standart rejimi 30 FPS: bu rejimda kechikish 7–21 ms va hech qanday
  yomonlashuv kuzatilmadi.

### 2.14 Lokalizatsiya va brend neytralligi (statik + build tekshiruvi)

| Tekshiruv | Natija |
|---|---|
| Android: foydalanuvchi matni faqat `res/values/strings.xml` da | PASSED — kodda hardcode qilingan o'zbekcha matn yo'q; 47 ta yozuv, 0 ta ishlatilmaydigan yozuv |
| Android: sabablar struktura sifatida (`SessionEndReason`, `ServerState`, `DiscoveryState`) | PASSED — `SessionStateMachineTest` + `strings.xml` xaritalash |
| Android: brend nomi interfeysda | PASSED — `monitor_subtitle` neytral ("Android monitorini…") |
| PC: barcha UI matni `Localization/Strings.resx` da | PASSED — 183 ta yozuv, XAML da 66 ta `{loc:Loc …}` |
| PC: sessiya tugash sabablari struktura sifatida, matnga taqdimotda aylantiriladi | PASSED — `SessionEndReason` (10 qiymat) + `DescribeSessionEnd` |
| PC: build va testlar lokalizatsiyadan keyin | PASSED — 0 warning, PC core 29/29 |
| PC: WPF oynasining **haqiqiy chizilishi** resurslardan | **NOT TESTED** — Windows host yo'q (resurs manifesti va `ResourceManager.GetString` build natijasida tekshirildi) |
| Brend nomlarini kod/hujjatdan olib tashlash | PASSED — test fixture nomlari ham neytral; qolgan "Papirus" faqat hujjatlarda *misol* sifatida |

### 2.15 Real qurilma ulanish mustahkamlanishi (transport / `OperationCanceledException`)

**Muammo (real qurilmalarda xabar qilingan):** ulanish/sessiya davomida "transport muammosi"
va `OperationCanceledException` ko'rinishidagi uzilish.

**ANIQ TOPILGAN SABAB (isbotlangan):** `LatestFrameQueue.Clear()` navbatni bo'shatardi, lekin
semaphore ruxsatini (permit) qaytarmasdi. Shundan keyin video yozuvchi oqim
`DequeueAsync` dan ruxsat bilan qaytib, **bo'sh navbatdan** o'qishga urinardi va
`Queue<T>.Dequeue()` **`System.InvalidOperationException: Queue empty.`** tashlardi.
`WriterLoopAsync` bu istisnoni ushlab sessiyani `VideoSendFailed` bilan yopardi — foydalanuvchi
ko'rgan aynan shu qator:

```text
Sessiya tugadi: Video uzatish to'xtadi (transport xatosi). (InvalidOperationException)
```

Isbot: eski navbat kodi bilan yozilgan regressiya testi aynan shu istisnoni beradi
(`LatestFrameQueue` "ClearThenDequeue" testi, eski kodda: `System.InvalidOperationException :
Queue empty.`), yangi kodda esa 29/29 test o'tadi.

**Qo'shimcha omillar (real tarmoqda kuchayadi):** PC'ning `ReaderLoopAsync` har
bir o'qishga 15 s timeout qo'yardi va u tugashi bilan sessiyani **yopardi**. Bitta jim o'qish
oynasi (Wi-Fi radio quvvat tejash rejimi, TCP qayta uzatishlari, GC pauzasi, kechikkan
`ping`) shu tariqa butun ekran uzatishni uzardi. Qo'shimcha omillar: `StartSessionAsync`
15 s ichida `session.ready` kelmasa `OperationCanceledException` ni qayta tashlardi (UI'da
"A task was canceled." ko'rinishida), monitor tomonda Wi-Fi radio quvvat tejash rejimi
oqimni to'xtatishi mumkin edi va birinchi TCP urinishi 8 s da uzilardi (uyg'onayotgan Wi-Fi
panelida tez-tez uchraydi).

**Tuzatishlar:**

| Qatlam | O'zgarish |
|---|---|
| PC queue | `LatestFrameQueue`: ruxsat va elementlar **bir qulf ostida** o'zgartiriladi; `Clear()` ruxsatlarni ham iste'mol qiladi; `DequeueAsync` bo'sh navbatni ko'rsa kutishni davom ettiradi — `Queue empty` istisnosi endi mumkin emas |
| PC writer | Kadr yozishdan oldin `_tls` lokal o'zgaruvchiga olinadi; xato bo'lsa logga kadr raqami/o'lchami/navbat holati/kechikishlar yoziladi (qayta yozish **yo'q**: chala yozilgan kadrni davom ettirish oqimni buzardi) |
| PC frames | Buzuq kadr (`width/height/quality/size`) endi **manbada** rad etiladi (`TryQueueFrame` → `InvalidFrames` hisoblagichi), yozuvchida istisno tashlamaydi |
| PC control | `SendControlAsync` yopilgan transportda istisno tashlamaydi (oddiy holat) |
| PC session | O'qish timeouti endi faqat o'qishni bo'shatadi; sessiya faqat **ikkala yo'nalish** 15 s jim bo'lganda yoki kiruvchi ma'lumot 30 s kelmaganda yopiladi |
| PC session | Bitta chegaralangan TCP qayta urinish (12 s), faqat `connect` bosqichida; natija jurnalga yoziladi |
| PC session | `LastStage` (`connect`→`tls`→`pairing`→`awaiting_approval`→`starting`→`streaming`→`ended`), `Diagnostics` hodisasi, `SinceLastInboundMs`/`SinceLastOutboundMs` |
| PC session | `session.ready` kutish 15 s → **30 s**, timeout endi aniq `TimeoutException` (bosqichli matn) |
| PC UI | Xato matni bosqichga bog'landi; "A task was canceled." o'rniga aniq sabab |
| Android | Sessiya davomida yuqori unumdorlikdagi Wi-Fi lock ushlanadi (radio quvvat tejash) |
| Android | `pair.result`→`session.start` kutishi 30 s (PC bilan bir xil byudjet) |
| Android | Ulanish hayotiy sikli logga yoziladi (`OIS-Net`: handshake, pair.request, session.ready, yopilish sababi; `OIS-Session`: Wi-Fi lock) — kod/token yozilmaydi |
| Android | UI callback'lari himoyalangan (`safeNotify`) va orientatsiya/immersive amallari try/catch da: UI xatosi sessiyani yoki ilovani o'ldirmaydi |
| Android | Kutilmagan istisno logga `OIS-Crash` tegi bilan yoziladi (`OisApplication`) — crash'ni transport xatosidan ajratish uchun |

**Tekshiruv (bajarilgan):**

| Test | Natija |
|---|---|
| `AnsweredPings_KeepTheSessionAliveOnAQuietLink` (jim tarmoqda heartbeat sessiyani ushlab turadi) | PASSED |
| `OneWayStall_DoesNotEndTheSessionWhileVideoStillFlows` (bir tomonlama jimlik 1× timeoutdan keyin ham davom etadi, 2× da `peer_timeout`) | PASSED |
| `ConnectFailure_ReportsTheConnectStage_AndRetriesOnce` (bosqich = `connect`, aynan bitta qayta urinish) | PASSED |
| PC core to'plami | 29/29 PASSED (shu jumladan navbat regressiyasi va buzuq kadr testi) |
| Protokol to'plami | 48/48 PASSED (shu jumladan `VideoFrameCodec.IsValid` chegaralari) |
| `emulator-e2e.sh` normal + `--fail-input` (real APK) | PASSED, sessiya tirik, Wi-Fi lock acquire/release logda tasdiqlangan |

**Tekshirilmagan:** haqiqiy Wi-Fi tarmog'ida uzilish/kechikish profillari (`tc netem` yoki
real router bilan) va real Windows `SendInput`; shuning uchun bu tuzatish real tarmoqda hali
**tasdiqlanmagan** (`NOT TESTED`). Agar uzilish takrorlansa, PC jurnalidagi bosqich
(`connect`/`tls`/`pairing`/`awaiting_approval`/`starting`/`streaming`) va
`Sessiya tugadi: … [kod]` qatorini yuboring — bu aniq sababni ko'rsatadi.

### 2.16 Tuzatishdan keyingi umumiy yugurish

| Komanda | Natija |
|---|---|
| `dotnet build OpenInteractiveShare.slnx -c Release` | Build succeeded, 0 warning |
| Protokol testlari | 48/48 PASSED |
| PC core testlari | 29/29 PASSED |
| Android JVM testlari | 35/35 PASSED |
| Loopback harness (6 stsenariy) | PASSED |
| `emulator-e2e.sh` (normal) | PASSED (tap/drag/rightclick, sessiya tirik) |
| `emulator-e2e.sh --fail-input` | PASSED (26 xato, sessiya tirik) |
| `emulator-e2e.sh` 45 s + 40 sensor amali | PASSED (FPS barqaror, crash yo'q) |
| PC `win-x64` publish | PASSED (`dist/pc/OpenInteractiveShare.exe`, 0 warning) |
| Android debug + release APK build | PASSED (`dist/android/`, release imzosiz) |

## 3. `NOT TESTED` ro'yxati (sabablari bilan)

| Element | Sabab |
|---|---|
| Windows EXE runtime (start, UI, GDI capture, `SendInput`) | Windows host yo'q |
| PC tomonidagi FPS/kechikish o'lchovlari | GDI + JPEG faqat Windows'da ishlaydi |
| `SendInput` rad etilishining **haqiqiy** sabablari (UIPI/administrator oynasi) |Windows host yo'q; stsenariy simulyatsiya qilindi |
| Windows BAT skriptlari | Windows host yo'q (statik ko'rik bajarilgan) |
| Real Wi-Fi LAN: discovery, uzilish, latency | Router/boshqa qurilma yo'q |
| Real interaktiv monitor panel (sensor, multitouch, DPI) | Qurilma yo'q |
| Ikki barmoq scroll (emulator/real) | Faqat JVM unit test |
| Ikki marta teginish (double-click) | Maxsus implementatsiya yo'q; ikki `click` yuboriladi |
| CPU/RAM sarfi profili | Faqat FPS/kechikish o'lchandi; profil olinmagan |
| Tarmoq yo'qotish/latency profillari (masalan `tc netem`) | O'tkazilmagan |
| Release APK o'rnatish | Imzosiz (keystore yo'q) |
| Inno Setup installer | Inno Setup o'rnatilmagan |
| Soatlab ishlash (8+ soat) | O'tkazilmagan |

## 4. Qabul mezonlari (joriy holat)

| # | Mezon | Holat | Dalil |
|---|---|---|---|
| 1 | Asosiy ulanish + uzatish oqimida takrorlanadigan crash yo'q | **PASSED (emulator)** | logcatda `FATAL EXCEPTION`/`ANR` yo'q; Windows `NOT TESTED` |
| 2 | Sensor amali sessiyani ataylab uzmaydi | **PASSED (emulator + unit + harness)** | 2.11, 2.12 |
| 3 | Haqiqiy ekran kontenti uzatiladi va chiziladi | **PASSED (sintetik kadr)** | real APK 58–60 FPS gacha chizdi; real GDI `NOT TESTED` |
| 4 | Ulanish holati komponentlar orasida izchil | **PASSED (unit)** | `SessionStateMachineTest` 8 ta test |
| 5 | Sensor hodisalari oqimni keraksiz uzmaydi | **PASSED (emulator)** | 45 s + 40 amal, FPS o'zgarmadi |
| 6 | Kadr navbati/xotira nazoratsiz o'smaydi | **PASSED** | navbat 2 (PC) / slot 1 (monitor); `renderMs` barqaror |
| 7 | FPS va kechikish o'lchandi | **PASSED (emulator)** | 2.8, 2.9, 2.13; Windows `NOT TESTED` |
| 8 | Ataylab uzish ishlaydi | **PASSED** | monitor `Uzish`, PC `Uzish`, harness |
| 9 | Takroriy ulanish/uzish sikllari | **PASSED (loopback)** | harness 6-stsenariy; emulatorda qo'lda |
| 10 | Refaktoring regressiya keltirmadi | **PASSED** | 2.16 (barcha eski testlar + yangi testlar) |
| 11 | Bitta kechikkan heartbeat sessiyani uzmaydi | **PASSED (unit + emulator)** | 2.15; real Wi-Fi `NOT TESTED` |
| 12 | Xato qaysi bosqichda ekani logdan aniqlanadi | **PASSED** | 2.15 (`LastStage`, bosqichli matnlar) |

## 5. Sessiya oxiri sabablari (monitor tomonida)

| Holat | `SessionEndReason` | Foydalanuvchi matni (o'zbekcha) |
|---|---|---|
| Foydalanuvchi `Uzish`/Back bosdi | `USER_DISCONNECT` | `session_end_user` |
| PC `disconnect` yubordi | `PEER_DISCONNECT` | `session_end_peer` |
| PC javob bermadi (20 s) | `PEER_TIMEOUT` | `session_end_timeout` |
| Buzilgan kadr/JSON | `PROTOCOL_ERROR` | `session_end_protocol` |
| Socket uzildi | `TRANSPORT_ERROR` | `session_end_transport` |
| PC `error` xabari | `PEER_ERROR` | `session_end_peer_error` |
| Ilova yopildi | `APP_CLOSED` | `session_end_app_closed` |

## 6. Xulosa

- **Tuzatilgan va tekshirilgan (emulator + unit + loopback):** sensor amali sessiyani uzishi
  (kritik nuqson), PC input xatosi izolyatsiyasi, kadr siyosati optimizatsiyasi, holat
  mashinasi, lokalizatsiya asoslari.
- **O'lchangan (emulator):** 30 FPS da 1920×1080, ~47 Mbit/s, monitor qayta ishlashi
  7–21 ms; 60 FPS da 58–60 FPS va ~95 Mbit/s; RTT 12 ms (loopback).
- **O'lchanmagan:** Windows GDI capture/`SendInput` narxi, real Wi-Fi kechikishi va
  yo'qotishlari, real monitor panelining dekod tezligi, CPU/RAM profili.
- Real Windows PC + real interaktiv monitor juftligida tizim **to'liq tasdiqlanmagan**:
  holat `PARTIALLY VERIFIED` (final hisobotga qarang).
