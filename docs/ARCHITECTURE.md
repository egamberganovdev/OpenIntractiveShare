# Arxitektura — Open Interactive Share

> Bu hujjat tizimning **haqiqiy** tuzilishini tasvirlaydi. Windows EXE ishga tushirilmagan
> va real Android interaktiv monitor (masalan, Papirus) sinalmagan; bu holatlar
> `docs/TEST_RESULTS.md` da `NOT TESTED` deb belgilangan. Arxitektura tavsifi kod va
> o'tkazilgan testlarga asoslangan.

## 1. Umumiy ko'rinish

Open Interactive Share — ikki qismli, faqat mahalliy tarmoqda (LAN/Wi-Fi) ishlaydigan tizim:

1. **Windows PC klienti** (`OpenInteractiveShare.exe`) — ekranni ushlaydi, JPEG kadrlar
   sifatida shifrlab yuboradi va monitordan kelgan teginishlarni Windows sichqonchasi
   harakatlariga aylantiradi.
2. **Android monitor ilovasi** (Android asosidagi interaktiv monitor) — TLS server ochadi,
   video kadrlarni ko'rsatadi va sensor teginishlarini PC ga qaytaradi.

Bulut, STUN/TURN yoki internet aloqasi **talab qilinmaydi**. PC hech qanday kiruvchi TCP
portini ochmaydi: u doim Android monitorning TLS serveriga chiquvchi mijoz bo'lib ulanadi.

```text
+---------------------------+                 +-------------------------------+
|   Windows PC (WPF)        |                 |   Android monitor (Kotlin)    |
|                           |                 |                               |
|  UI (MainWindow)          |                 |  MainActivity                 |
|    |                      |                 |    |                          |
|  ScreenCaptureLoop        |   TLS 1.2/1.3   |  TlsServer (SSLServerSocket)  |
|    |  (GDI + JPEG)        |<----------------|    |                          |
|  LatestFrameQueue (2)     |                 |  VideoTouchView               |
|    |                      |                 |    |                          |
|  SecureSessionClient -----+---- TCP ------+|  TouchTracker                 |
|    |                      |    47821       |    |                          |
|  RemoteInputController    |                 |  TlsIdentity (ECDSA P-256)    |
|    |                      |                 |  PairingManager               |
|  WindowsMouseSink         |   UDP 47820     |  DiscoveryResponder           |
|    (SendInput)            |---------------->|                               |
+---------------------------+                 +-------------------------------+
```

## 2. Texnologiya tanlovi va sabablari

| Qism | Tanlov | Sabab |
|---|---|---|
| PC UI | WPF, `net10.0-windows` | .NET 10 LTS barqaror; WinUI 3 paketlari bilan solishtirganda Linuxda cross-publish qilish va sinash osonroq. |
| PC ekran ushlash | GDI `Graphics.CopyFromScreen` + GDI+ JPEG | Windows 10/11 da qo'shimcha paket talab qilmaydi; `Windows.Graphics.Capture` murakkabroq va u bilan cross-build tekshirish qiyin. |
| Sichqoncha | `SendInput` (absolute, virtual desktop) | Rasmiy, admin huquqi talab qilmaydi, PerMonitorV2 DPI bilan to'g'ri ishlaydi. |
| Video | MJPEG over TLS (uzunlik prefiksi bilan) | Har ikki platformada standart kutubxonalar yetarli; WebRTC'ning native qurilmalari va licenziya tekshiruvlari bu muhitda bajarib bo'lmaydi. Kamchiliklari pastda. |
| Android UI | Kotlin + AppCompat + `View`/`Canvas` | Kam bog'liqlik, monitor panellari uchun yetarli; Compose'dan yengilroq. |
| TLS | Android — server, PC — mijoz; TLS 1.2/1.3 | Har ikki tomonda ham JSSE, ham .NET `SslStream` mavjud; sertifikat boshqaruvi tushunarli. |
| Discovery | UDP broadcast (47820) + qo'lda IP | mDNS qo'shimcha kutubxona talab qiladi va ba'zi routerlarda ishonchsiz; broadcast + nonce soddaroq. |
| Kod almashish | 6 xonali kod, TLS `pair.request` ichida | Kod faqat TLS kanal ochilgach yuboriladi, ochiq tarmoqda ko'rinmaydi. |

### 2.1 Ongli chetlanish: WebRTC o'rniga MJPEG

Talabda "WebRTC yoki boshqa mos transportni baholang" deyilgan. WebRTC quyidagi sabablarga
ko'ra tanlanmadi:

- Android uchun `org.webrtc` AAR va Windows uchun native WebRTC qurilmalari kerak; ularning
  licenziyasi va binary taqdimoti alohida tekshirishni talab qiladi va bu muhitda
  (internetsiz, faqat Linux host) ishonchli tekshirib bo'lmadi.
- WebRTC LAN-only rejimda ham ICE/STUN mantiqiy qatlamini talab qiladi; STUN ishlamasa
  qo'lda signaling kerak bo'ladi. Bu loyihaning soddalik maqsadiga zid.

MJPEG'ning **haqiqiy o'lchangan** cheklovi: bitta 1280×720 sintetik JPEG kadr 10 FPS da
~4,6 Mbit/s berdi (emulator probe, `docs/TEST_RESULTS.md`). Real ish stolida 30 FPS da
yuklama sezilarli darajada yuqori bo'ladi; H.264/H.265 bilan solishtirganda MJPEG siqilmaydi
(har kadr to'liq JPEG). Bu LAN uchun qabul qilinadi, lekin WAN yoki past tezlikli Wi-Fi uchun
tavsiya etilmaydi.

## 3. Windows PC klienti

### 3.1 Loyihalar

| Loyiha | Vazifa |
|---|---|
| `src/pc-client/OpenInteractiveShare.Pc` | WPF UI, GDI ekran ushlash, `SendInput`, discovery UI |
| `src/pc-client/OpenInteractiveShare.Pc.Core` | TLS sessiya, input siyosati, navbat, adaptiv sifat, discovery |
| `src/shared-protocol/OpenInteractiveShare.Protocol` | Kanonik wire protokol (ikkala tomon ham shundan foydalanadi) |

### 3.2 UI (`MainWindow.xaml`)

- Monitorlarni **Qidirish** (2,5 s UDP oynasi) va ro'yxatdan tanlash; IP/port qo'lda kiritish.
- 6 xonali kod maydoni: faqat raqamlar, paste tekshiruvi, Enter bilan ulanish.
- Displey tanlash (`Screen.AllScreens`), sifat rejimi va FPS tanlash.
- Sessiya banneri, holat kartasi, diagnostika (FPS, RTT, JPEG sifati, kadr o'lchami,
  yuborilgan/tushirilgan, protokol xatolari, navbat).
- Voqealar jurnali (uzbek tilida, 250 yozuv bilan cheklangan).
- **Uzish** va oynani yopish oqimi bosilgan tugmalarni majburiy bo'shatadi.

### 3.3 Ekran ushlash oqimi

`ScreenCaptureLoop` bitta displeyni tanlab quyidagicha ishlaydi:

1. `CopyFromScreen` bilan 24 bpp bitmap olinadi.
2. Sifat rejimidagi maksimal o'lchamdan katta bo'lsa, bilinear kichraytiriladi.
3. JPEG GDI+ enkoderi bilan **xotirada** kodlanadi (diskka yozilmaydi).
4. `SecureSessionClient.TryQueueFrame` orqali navbatga qo'yiladi.

`AdaptiveQualityController` har kadr uchun ketgan vaqtni (enkod + navbat holati) kuzatadi va
JPEG sifatini rejim chegaralari ichida (odatda 40–85) pasaytiradi yoki oshiradi.

`LatestFrameQueue` — sig'imi **2** bo'lgan navbat: to'lib qolsa eng eski kadr tashlanadi.
Bu sekin monitor tarmoqni orqada qoldirib, kechikishning cheksiz o'sishini oldini oladi.

### 3.4 Sessiya va tarmoq

`SecureSessionClient` mas'ul:

- TCP ulanish + TLS handshake (10 s chegara), TLS 1.2/1.3, SNI `openinteractive-share.local`.
- Sertifikat barmoq izini SHA-256 bilan hisoblash; discovery'dan kelgan kutilgan barmoq izi
  mavjud bo'lsa, mos kelmasa handshake rad etiladi (constant-time taqqoslash).
- Kod tekshiruvi jarayoni: `pair.request` yuborish va `pair.result` kutish (90+5 s).
- `session.start` → `session.ready` almashinuvi (15 s chegara).
- Uchta fon vazifasi: **reader** (input/pong/disconnect/error), **writer** (video),
  **heartbeat** (har 5 s `ping`).
- **Liveness ikki tomonlama.** O'qishdagi 15 s timeout faqat o'qishni bo'shatadi va liveness
  qayta tekshiriladi; sessiya faqat ikkala yo'nalish ham 15 s jim qolsa (yoki kiruvchi
  ma'lumot 30 s kelmasa) `PEER_TIMEOUT` bilan yopiladi. Shuning uchun bitta kechikkan
  `ping`/Wi-Fi qayta uzatishi sog'lom ekran uzatishni uzmaydi.
- **Bosqichli diagnostika.** `LastStage` (`connect` → `tls` → `pairing` → `awaiting_approval`
  → `starting` → `streaming` → `ended`) va `Diagnostics` hodisasi UI jurnaliga yoziladi;
  `SinceLastInboundMs`/`SinceLastOutboundMs` haqiqiy uzilishni aniqlashga yordam beradi.
- **Bitta chegaralangan TCP qayta urinish.** Faqat `connect` bosqichida (TLS yoki pairing
  baytlari yuborilmasdan) — Wi-Fi radio uyg'onishi/ARP uchun; dublikat sessiya yaratmaydi.
  Boshqa bosqichlarda avtomatik qayta urinish yo'q.
- Uzilishda: navbat tozalanadi, transport yopiladi, `SessionEnded` hodisasi bir marta beriladi.

### 3.5 Kiritishni qo'llash

`RemoteInputController` + `WindowsMouseSink`:

- Normallashtirilgan koordinata (`0..1`) tanlangan displey to'rtburchagiga aylantiriladi:
  `x = left + round(nx * (width - 1))`.
- `SendInput` absolute rejimida **virtual desktop** bo'ylab ishlaydi, shuning uchun ko'p
  monitorli tizimda ham to'g'ri joylashadi; jarayon PerMonitorV2 DPI-aware.
- Bosilgan tugmalar to'plami yuritiladi; `ReleaseAll` har bir tugmani alohida bo'shatadi va
  bitta xato qolganlarini to'smaydi.
- Uzilish, `cancel`, capture xatosi va oyna yopilishi — hammasi `ReleaseAll` ni chaqiradi.
- **Sensor amali xatosi sessiyani yopmaydi**: agar `SendInput` rad etilsa (UIPI, faol
  administrator oynasi, bloklangan sessiya), `SecureSessionClient` xatoni ushlaydi,
  `InputApplyFailed` hodisasini beradi, UI tugmalarni bo'shatadi (`ReleaseAll`) va ekran
  uzatish davom etadi. Xato hisoblanadi (`InputApplyFailures`) va jurnalga yoziladi;
  foydalanuvchi UI'da ham ogohlantirishni ko'radi. Lokal kirish narxi
  (`LastInputApplyMicroseconds`) diagnostikada ko'rsatiladi.
- Bitta sensor amali uchun qo'llash vaqti odatda 1 ms dan kichik (uchta `SendInput`
  chaqiruvi); bu qiymat Windows'da o'lchanishi kerak (`NOT TESTED`, Linux host).

### 3.6 Cheklovlar

- GDI capture himoyalangan oyna kontentini (DRM, ba'zi bank ilovalari) qora ko'rsatishi mumkin.
- `SendInput` boshqa jarayonga yuboradi, lekin **yuqori integrallik darajasidagi** (admin)
  oynaga kiritish UIPI tomonidan bloklanishi mumkin. Bu Windows'ning xavfsizlik cheklovi;
  PC klient admin huquqi talab qilmaydi (`asInvoker`).
- Faqat bitta displey uzatiladi; to'liq virtual desktop emas.

## 4. Android monitor ilovasi

### 4.1 Komponentlar

| Fayl | Vazifa |
|---|---|
| `MainActivity.kt` | Taqdimot qatlami: holatni chizish, statistika, foydalanuvchi amallari |
| `session/MonitorSessionController.kt` | Sessiya va ulanish egasi: TlsServer + discovery + pairing |
| `session/SessionStateMachine.kt` | Sof holat qoidalari (IDLE → AWAITING_APPROVAL → APPROVED → STREAMING) |
| `ui/VideoStreamDecoder.kt` | Kadrlarni fon oqimida dekodlash, "eng yangi kadr" siyosati |
| `ui/LatestFrameSlot.kt` | Bitta slotli navbat siyosati (sof Kotlin, unit test bilan) |
| `ui/VideoTouchView.kt` | JPEG'ni aspect nisbatini saqlab chizish, teginishlarni yig'ish |
| `ui/TouchTracker.kt` | Sof holat mashinasi: tap, drag, long-press, scroll |
| `ui/VideoGeometry.kt` | Letterbox/pillarbox hisoblash, normallashtirish |
| `net/TlsServer.kt` | TLS server, pairing, sessiya, sensor input yuborish |
| `net/TlsIdentity.kt` | Har ishga tushishda yangi ECDSA P-256 sertifikat |
| `net/Der.kt` | Minimal DER/X.509 kodlovchi |
| `net/DiscoveryResponder.kt` | UDP 47820 so'rovlariga javob |
| `protocol/*.kt` | Protokol konstantalari, kadr o'qish/yozish, pairing mantiqi, sabab enumlari |

### 4.2 Kod va tasdiqlash

- `PairingManager` CSPRNG (`SecureRandom`) bilan 100000–999999 kod yaratadi.
- Kod TTL 120 s; har 500 ms UI yangilanadi; tugashidan 20 s oldin ogohlantirish rangi.
- 5 xato urinish → 30 s bloklash + **yangi kod**.
- Kod to'g'ri kelib, server `pair.request` ni qabul qilgach, kod darhol **bir martalik**
  qilinadi va ekranda "Qabul qilish / Rad etish" oynasi chiqadi (90 s kutish).
- Faqat tasdiqlangach sessiya tokeni beriladi; tasdiqlashsiz video yoki input yo'q.
- Bir vaqtda faqat bitta faol sessiya (`SessionGate`); boshqasi `busy` oladi.

### 4.3 Video va teginish

- `VideoStreamDecoder` JPEG'ni **bitta** fon oqimida (`ois-decode`) dekodlaydi va natijani
  asosiy oqimga e'lon qiladi. Back-pressure siyosati: kutayotgan kadrlar uchun **bitta slot**
  (`LatestFrameSlot`); yangi kadr kutayotganini almashtiradi. Shu sababli navbat cheksiz
  o'smaydi, kechikish to'plamaydi va dekoder har doim **eng yangi** kadrni ishlaydi
  (`replaced` hisoblagichi qancha eski kadr tashlanganini ko'rsatadi).
  O'lchov: bir xil qurilma va 60 FPS kirishda yangi siyosat 1080p da ~59 FPS, eski
  "band bo'lsa tashla" siyosati ~47 FPS berdi (`docs/TEST_RESULTS.md` 2.13).
- JPEG qabul qilingan bufer ichidan offset bilan o'qiladi — kadr uchun qo'shimcha nusxa
  olinmaydi.
- `VideoTouchView` kadrni markazga joylashtiradi (letterbox/pillarbox); **bar ichidagi
  teginishlar e'tiborsiz** qoldiriladi, ya'ni koordinata xatosi yuzaga kelmaydi.
- `TouchTracker` qarorlari:
  - `DOWN` → holat `PENDING` (hali hech narsa yuborilmaydi).
  - Slop'dan oshgan harakat → `down` (boshlanish nuqtasida) + `move`.
  - Slop ichida qo'yib yuborish → `click`.
  - Uzoq bosish (tizim `longPressTimeout`) → `rightclick` (chap tugma bosilmaydi).
  - Ikki barmoq → sentroid harakati 36 dp qadam bilan `scroll` (±120 wheel notch) ga
    aylanadi; drag bosilgan bo'lsa avval `cancel`.
  - Bekor qilish/uzilishda holat tozalanadi.
- "O'ng klik" tugmasi oxirgi ma'lum nuqtada `rightclick` yuboradi (masofadan turib sichqoncha
  ishlamay qolgan holatlar uchun).
- Sessiya boshida ekran avtomatik landshaft + immersive rejimga o'tadi.
- Sensor amali faqat `MonitorState.STREAMING` da yuboriladi; sessiya yo'q bo'lsa UI aniq
  xabar beradi (`touch_send_failed`), hech narsa jimgina yo'qolmaydi.
- Sessiya davomida monitor **yuqori unumdorlikdagi Wi-Fi lock** ushlaydi
  (`WIFI_MODE_FULL_LOW_LATENCY`, Android 10 dan eski qurilmalarda `WIFI_MODE_FULL_HIGH_PERF`)
  va sessiya tugagach bo'shatadi (`MonitorSessionController`). Real panellar aks holda
  kadrlar orasida radio quvvat tejash rejimiga tushib, oqimni to'xtatadi va bu
  "ulanish uzildi" ko'rinishida namoyon bo'ladi.

### 4.3.1 Qatlamlar va egalik (Clean Architecture bo'yicha)

| Qatlam | Monitor ilovasi | PC klienti |
|---|---|---|
| Taqdimot | `MainActivity`, `ui/VideoTouchView`, `ui/VideoStreamDecoder` | `MainWindow.xaml(.cs)`, `Localization/*` |
| Domen | `session/SessionStateMachine`, `protocol/PairingManager`, `protocol/Protocol*` | `OpenInteractiveShare.Protocol` (`InputPolicy`, `CoordinateMapper`, `ProtocolValidator`) |
| Ma'lumot/infratuzilma | `net/TlsServer`, `net/TlsIdentity`, `net/DiscoveryResponder`, `session/MonitorSessionController` | `Pc.Core/SecureSessionClient`, `DiscoveryClient`, `LatestFrameQueue`, `Services/ScreenCaptureLoop`, `Services/WindowsMouseSink` |

Qoidalar:

- **Sessiyani faqat bitta komponent ochadi/yopadi.** Monitorda bu
  `MonitorSessionController` (+ uning `SessionStateMachine` i); `MainActivity` faqat niyat
  bildiradi (`requestDisconnect`, `acceptPendingApproval`, `sendSensorAction`).
  PC'da sessiya egaligi `SecureSessionClient` da; UI faqat `DisconnectAsync` chaqiradi.
- **Matn taqdimotda.** Transport qatlami sabablarni struktura sifatida qaytaradi
  (`SessionEndReason`, `ServerState`, `DiscoveryState`); foydalanuvchi matni faqat
  `res/values/strings.xml` (Android) va `Localization/Strings.resx` (PC) da.
- **Kadr/input buferlari chegaralangan**: PC navbati 2 (drop-oldest), monitor sloti 1
  (latest), input navbati 64 (critical uchun tozalanadi).
- **Xatolar ajratilgan**: transport xatosi sessiyani yopadi; *ilova* xatosi (dekodlash,
  UI, `SendInput`) yopmaydi — u hisoblanadi va jurnalga yoziladi.

### 4.4 Ruxsatlar

| Ruxsat | Sabab |
|---|---|
| `INTERNET` | TCP/TLS server va socket |
| `ACCESS_NETWORK_STATE` | Wi-Fi holatini ko'rsatish |
| `ACCESS_WIFI_STATE` | `WifiManager` multicast lock |
| `CHANGE_WIFI_MULTICAST_STATE` | UDP broadcast discovery ishonchli ishlashi uchun |
| `CHANGE_WIFI_STATE` | Android 10+ da low-latency Wi-Fi lock rejimi uchun |
| `WAKE_LOCK` | Sessiya davomida Wi-Fi radio yuqori unumdorlik rejimida ushlanadi (quvvat tejash oqimni to'xtatmasligi uchun) |

Runtime (foydalanuvchi tasdiqlaydigan) ruxsatlar **yo'q**: kamera, mikrofon, saqlash yoki
joylashuv so'ralmaydi. `usesCleartextTraffic="false"`, `allowBackup="false"`.

## 5. Ma'lumot oqimi (tipik sessiya)

```text
1. Monitor ilovasi: TLS server (47821) + UDP discovery (47820) ishga tushadi, kod ko'rsatiladi.
2. PC: UDP broadcast "discovery.request" (nonce) → monitor "discovery.response"
   (nom, model, port, nonce, sertifikat SHA-256 barmoq izi).
3. PC: TCP 47821 → TLS handshake (Android sertifikatini TOFU/barmoq izi bilan tekshiradi).
4. PC → pair.request{code, pcName, nonce}; monitor kodni tekshiradi va foydalanuvchiga
   tasdiqlash oynasini ko'rsatadi.
5. Foydalanuvchi "Qabul qilish" → monitor → pair.result{accepted, sessionId, sessionToken}.
6. PC → session.start{token, width, height, fpsCap} → monitor → session.ready.
7. PC: GDI capture → JPEG → navbat (2) → TLS video kadrlari.
8. Monitor: JPEG dekod → ekranda chizish.
9. Monitor teginishi → TouchTracker → input{seq, action, x, y} → PC policy tekshiruvi →
   CoordinateMapper → SendInput.
10. Har 5 s: PC → ping; monitor → pong (RTT o'lchanadi). 15 s javobsiz → uzish.
11. Uzish: ikki tomonda ham tugma; PC bosilgan tugmalarni bo'shatadi, monitor kadrni
    tozalaydi va yangi kod yaratadi.
```

## 6. Xavfsizlik arxitekturasi (qisqa)

Batafsil tahdid modeli `docs/PROTOCOL.md` da. Asosiy tamoyillar:

- **Kod + tasdiq**: kod faqat TLS ichida yuboriladi, 120 s yashaydi, bir martalik, 5 xatodan
  keyin bloklanadi. Kodning o'zi sessiya ochish uchun yetarli emas — monitor foydalanuvchisi
  tasdiqlashi shart.
- **Shifrlash**: video va boshqaruv bir xil TLS 1.2/1.3 kanalida; alohida shifrlanmagan
  oqim yo'q.
- **Identifikatsiya**: har ishga tushishda yangi ECDSA P-256 sertifikat; PC barmoq izini
  hisoblab ko'rsatadi va discovery'dan kelgan qiymatga qarab tekshiradi.
- **Kiritishni tekshirish**: sessiya ID mosligi, action ro'yxati, koordinatalar `[0,1]`,
  scroll chegarasi, monoton `seq` (replay/duplicate rad), token-bucket 120 hodisa/s.
  `up` va `cancel` hech qachon rate-limit qilinmaydi.
- **Minimal ekspozitsiya**: Windows'da kiruvchi port yo'q; Android faqat kerakli ikkita portni
  tinglaydi. Discovery javoblari autentifikatsiyalanmagan (faqat e'lon), lekin ular hech qanday
  sirni oshkor qilmaydi.
- **Maxfiylik**: kadrlar faqat xotirada; diskka yozish, bulutga yuklash, yozib olish yo'q.

### 6.1 Ochiq qolgan xavf (halol ro'yxat)

- Discovery javobini soxtalashtirish mumkin; barmoq izi tekshiruvi faqat discovery'dan kelgan
  qiymat ishlatilganda himoya beradi. Qo'lda ulanishda TOFU qo'llanadi va foydalanuvchi
  barmoq izini solishtirishi mumkin, lekin bu avtomatik emas.
- TLS'ning o'zi MITM'ga qarshi faqat sertifikat pin qilinmaguncha to'liq himoya bermaydi.
  Hujumchi bir marta TOFU oynasida bo'lishi mumkin. Bu LAN + qisqa kod + foydalanuvchi
  tasdiqlash kombinatsiyasi bilan yumshatilgan, lekin "to'liq mustahkam" deb da'vo qilinmaydi.
- `pair.request` ichidagi kod shifrlangan kanalda ketadi, ammo PC tomonida kod xotirada
  vaqtincha saqlanadi; loglarga yozilmaydi.
- Bu maxsus protokol "LAN bo'lgani uchun xavfsiz" deb hisoblanmaydi.

## 7. Xatolarga chidamlilik

- **Heartbeat**: PC 5 s da ping; 15 s ichida pong kelmasa sessiya xato bilan yopiladi.
  Android o'qish socketida 20 s timeout (PC'ning 15 s dan kattaroq, tarmoq kechikishida
  ikki tomon bir vaqtda uzmasligi uchun).
- **Kadr navbati**: PC'da chegaralangan (2), drop-oldest; monitorda bitta slot (latest).
- **Input navbati**: 64 yozuv, `up`/`cancel` uchun navbat tozalanadi; monitorda `up`/`cancel`
  hech qachon tashlab yuborilmaydi va rate-limit qilinmaydi.
- **Protokol xatolari**: faqat *kadr darajasidagi* xatolar hisoblanadi; PC 20 tadan keyin
  sessiyani xato bilan yopadi. Radar etilgan input (replay/noto'g'ri qiymat) alohida
  hisoblanadi (`rejectedInputs`) va sessiyani yopmaydi. Android notanish JSON turlarini
  e'tiborsiz qoldiradi; buzilgan video kadr tashlanadi (ketma-ket 12 tadan keyin xato).
- **Ilova xatolari izolyatsiya qilingan**: monitorda `TlsServer` listener chaqiruvlarini
  himoyalaydi (`notifyListener`), ya'ni dekodlash/UI/statistika xatosi transport sessiyasini
  yopa olmaydi; PC'da input qo'llash xatosi sessiyani yopmaydi.
- **Qayta ulanish**: uzilgach monitor `forceNew()` bilan yangi kod yaratadi; PC yangi kod
  bilan qaytadan ulanadi. Avtomatik qayta ulanish ataylab yo'q: har sessiya yangi kod va
  yangi tasdiqlashni talab qiladi.

## 7.1 Lokalizatsiya (o'zbek — standart til)

- **Android:** barcha foydalanuvchi matni `app/src/main/res/values/strings.xml` da (47 ta
  yozuv). Kodda hardcode qilingan matn yo'q: transport qatlami sabablarni enum sifatida
  beradi (`SessionEndReason`, `ServerState`, `DiscoveryState`), `MainActivity` ularni
  resursga bog'laydi. Boshqa til uchun `res/values-<locale>/strings.xml` qo'shish yetarli.
- **PC:** barcha UI matni `Localization/Strings.resx` da (183 ta yozuv), `Strings.Get/Format`
  orqali o'qiladi; XAML `{loc:Loc Key=...}` markup extensionidan foydalanadi
  (`Localization/LocExtension.cs`). Standart madaniyat — `uz-Latn-UZ`.
- **Sabab kodlari tildan mustaqil:** `SessionEndReason` (PC) va `SessionEndReason` (Android)
  qiymatlari protokol/mantiq uchun ishlatiladi, matnga aylantirilishi faqat taqdimot
  qatlamida bo'ladi. Diagnostik log va testlar barqaror tokenlarni chop etadi
  (masalan `reason=user_disconnect`, `peer_timeout`).
- **Brendga bog'liqlik yo'q:** qurilma nomi faqat `Build.MANUFACTURER`/`Build.MODEL` dan
  olinadi va hech qanday ulanish qaroriga ta'sir qilmaydi; ilova nomi — loyihaning o'z nomi.
- **Qolgan texnik qarz:** `Pc.Core` ichidagi bir nechta *diagnostik* satr (masalan,
  `DiscoveryClient.LastError`, `RemoteInputController` qo'riqchi xabari) inglizcha va
  resursga chiqarilmagan — ular UI'da lokalizatsiya qilingan shablon ichiga joylashtiriladi
  (`{0}` sifatida). Buni to'liq lokalizatsiya qilish uchun matnni ham resursga ko'chirish
  kerak (kelgusi ish).

## 8. Joylashtirish

- PC: `dist/pc/` self-contained publish papkasi (Windows 10/11 x64).
- Android: `dist/android/OpenInteractiveShare-monitor-debug.apk` (sinov uchun) yoki
  imzolangan release APK (foydalanuvchi kaliti bilan).
- Qo'shimcha xizmat, servis, registry yozuvi yoki firewall qoidasi talab qilinmaydi.
- Inno Setup skripti (`scripts/installer/OpenInteractiveShare.iss`) mavjud, lekin bu muhitda
  **kompilyatsiya qilinmagan**.

## 9. Kelajakdagi yaxshilanishlar

1. H.264/H.265 yoki VP8/WebRTC transportini baholash (tarmoq yuklamasini kamaytirish).
2. Sertifikatni qurilma kalitida saqlash (per-launch o'rniga) + PC tomonida pin eslab qolish.
3. Ikki marta bosish (double-click) deteksiyasi; hozircha ikki marta teginish ikki `click`
   yuboradi, Windows ularni odatda double-click sifatida qabul qiladi, lekin bu maxsus
   sinalmagan.
4. Sessiya davomida sifat/FPS ni foydalanuvchi jonli o'zgartirishi.
5. Ko'p monitorli uzatish (har displey uchun alohida oqim).
