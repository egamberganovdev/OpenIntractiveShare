# Protokol spetsifikatsiyasi — Open Interactive Share v1

> Normativ manba — `src/shared-protocol/OpenInteractiveShare.Protocol/` (C#) va u bilan
> sinxron `src/android-monitor/app/src/main/java/uz/openinteractive/share/protocol/` (Kotlin).
> Kod va hujjat bir-biriga zid bo'lsa, testdan o'tgan kod hisobga olinadi va hujjat tuzatiladi.

## 1. Asosiy parametrlar

| Parametr | Qiymat |
|---|---|
| Protokol versiyasi | `1` |
| TLS porti | TCP `47821` |
| Discovery porti | UDP `47820` |
| Kod amal qilish muddati | 120 s |
| Kod uzunligi | 6 raqam (100000–999999) |
| Xato urinishlar chegarasi | 5 ta → 30 s bloklash + yangi kod |
| Tasdiqlash kutish vaqti | 90 s |
| PC ulanish (TCP) timeouti | 8 s; bir marta qayta urinish 12 s (`connect` bosqichida, TLS/pairing baytlari yuborilmasdan) |
| PC `pair.result` kutish timeouti | 95 s (90 + 5) |
| TLS handshake timeouti | Android: 10 s socket; PC: 10 s |
| Sessiya boshlash kutish (`session.ready`) | PC: 30 s; Android `pair.result`→`session.start` kutishi: 30 s |
| Heartbeat intervali | 5 s (PC → `ping`) |
| Heartbeat timeouti | PC: 15 s (liveness oynasi); Android o'qish socketi: 20 s |
| O'lik peer aniqlash (PC) | Ikkala yo'nalish ham 15 s jim → uziladi; faqat **kiruvchi** ma'lumot 30 s kelmasa ham uziladi |
| Maksimal control (JSON) yuki | 64 KiB |
| Maksimal video yuki | 8 MiB |
| Maksimal kadr o'lchami | 7680 px (tomon) |
| Ketma-ket buzilgan video kadr chegarasi | 12 ta (keyin sessiya protokol xatosi bilan yopiladi) |
| Input tezligi chegarasi | 120 hodisa/s, burst 120 |
| G'ildirak notch qiymati | 120 |
| Scroll delta chegarasi | ±1200 |
| TLS versiyalari | TLS 1.2 va TLS 1.3 |
| SNI / sertifikat SAN | `openinteractive-share.local` |

## 2. Transport

- Android — **TLS server**, PC — **TLS mijoz**. PC har doim tashabbuskor; Windows'da kiruvchi
  port ochilmaydi.
- TCP `NoDelay` yoqilgan (kichik kechikish uchun).
- TLS 1.2/1.3 ikkalasi ham yoqilgan; amalda TLS 1.3 tanlandi (emulator sinovida
  `TLS_AES_256_GCM_SHA384` qayd etildi).
- Android sertifikati: har ilova ishga tushishida generatsiya qilinadigan **ECDSA P-256**
  o'z-o'zini imzolagan X.509, `SHA256withECDSA`, CN `Open Interactive Share Monitor`,
  SAN DNS `openinteractive-share.local`, amal muddati ~11 yil (`notBefore = -365 kun`,
  `notAfter = +4015 kun`). Xususiy kalit faqat jarayon xotirasida yashaydi.
- PC sertifikatni tekshiradi:
  1. `SHA256(cert.RawData)` hisoblanadi;
  2. discovery javobida `tlsFingerprint` bo'lsa, **aynan shu qiymat** talab qilinadi
     (constant-time taqqoslash);
  3. aks holda TOFU (trust-on-first-use) qabul qilinadi va barmoq izi foydalanuvchiga
     ko'rsatiladi.
- `CertificateRevocationCheckMode = NoCheck`, client certificate talab qilinmaydi
  (`needClientAuth = false`).

## 3. Kadrlash (framing)

Har bir TCP xabar quyidagi konvertda yuboriladi:

```text
+----------------+------------+-------------------------------+
| uint32 BE      | uint8      | payload                       |
| length         | type       |                               |
+----------------+------------+-------------------------------+
```

- `length` = `1 + payload.Length` (ya'ni type bayti ham hisobga olinadi).
- `type = 1` — video (JPEG), `type = 2` — control (JSON UTF-8).
- Yaroqli `length`: 2 … 8 MiB + 1. Video uchun yuk ≤ 8 MiB, JSON uchun ≤ 64 KiB.
- Noma'lum type yoki noto'g'ri uzunlik → protokol xatosi, ulanish yopiladi.
- Oqim tugashi (EOF) uzilish hisoblanadi; yakuniy "bo'sh" EOF norma.

## 4. Video yuki (type = 1)

```text
offset  size  maydon
0       4     frameId      int32,  big-endian, > 0
4       8     timestampMs  int64,  big-endian, Unix epoch ms
12      2     width        uint16, big-endian, 1..7680
14      2     height       uint16, big-endian, 1..7680
16      1     quality      uint8,  1..100
17      ...   JPEG ma'lumotlari (> 0 bayt)
```

- Header hajmi 17 bayt.
- JPEG dekodlash monitor tomonida; buzilgan JPEG tashlanadi va hisoblanadi (`failed`,
  `badFrames`).
- **Bitta buzilgan kadr hech qachon sessiyani yopmaydi**: monitor kadrni tashlab, keyingisini
  kutadi. Faqat **ketma-ket 12 ta** yaroqsiz kadr (o'lcham/sifat/uzunlik xato) protokol
  xatosi hisoblanadi va sessiya yopiladi. Bitta yaroqli kadr hisoblagichni nolga qaytaradi.
- Kadrlar ketma-ketligi uzilishi mumkin (drop-oldest navbati); `frameId` monoton o'sadi,
  lekin uzluksiz bo'lishi shart emas.
- Monitor JPEG'ni qabul qilingan bufer ichidan **nusxa olmasdan** o'qiydi
  (`decodeByteArray(payload, offset, length)`); har kadr uchun ortiqcha nusxa yo'q.

## 5. Control xabarlari (type = 2, JSON)

Barcha JSON maydonlari camelCase; faqat zarur maydonlar yuboriladi (`null` tushirib
qoldiriladi). Noma'lum maydonlar e'tiborsiz qoldiriladi.

### 5.1 `pair.request` (PC → monitor)

```json
{
  "type": "pair.request",
  "protocolVersion": 1,
  "code": "123456",
  "pcName": "DESKTOP-ABC",
  "pcId": "8F3A...",
  "clientNonce": "base64..."
}
```

Tekshiruvlar: `protocolVersion == 1`; `code` — 6 raqam; `pcName` 1–64 belgi; `pcId` 1–128
belgi; `clientNonce` 1–128 belgi (PC validatori). Android qo'shimcha `code` uzunligi/raqamliligi,
`pcName` va `pcId` bo'sh emasligini tekshiradi.

### 5.2 `pair.result` (monitor → PC)

Muvaffaqiyat:

```json
{
  "type": "pair.result",
  "accepted": true,
  "sessionId": "9f2c...",
  "sessionToken": "base64url...",
  "monitorName": "Android Monitor",
  "protocolVersion": 1
}
```

Rad etish:

```json
{
  "type": "pair.result",
  "accepted": false,
  "reason": "invalid_code",
  "monitorName": "Android Monitor",
  "protocolVersion": 1
}
```

`reason` qiymatlari:

| reason | Ma'no |
|---|---|
| `invalid_code` | Kod xato |
| `expired_code` | Kod muddati tugagan |
| `too_many_attempts` | 5 xato → 30 s bloklash |
| `rejected` | Foydalanuvchi "Rad etish" ni bosdi |
| `approval_timeout` | 90 s ichida tasdiqlanmadi |
| `busy` | Boshqa faol sessiya bor |
| `invalid_request` | So'rov maydonlari yaroqsiz |
| `protocol_mismatch` | Versiya mos emas |

Ichki holatlarda (`superseded`, `activity_destroyed`) `rejected` o'rniga shu matn ham kelishi
mumkin; PC noma'lum sababni umumiy xabar bilan ko'rsatadi.

### 5.3 `session.start` (PC → monitor)

```json
{
  "type": "session.start",
  "sessionId": "9f2c...",
  "sessionToken": "base64url...",
  "width": 1920,
  "height": 1080,
  "fpsCap": 30
}
```

Tekshiruvlar: `sessionId` mos, token constant-time mos, `width`/`height` 64–7680,
`fpsCap` 1–60. Xato bo'lsa monitor `error{code:"auth"}` yuboradi va ulanishni yopadi.

### 5.4 `session.ready` (monitor → PC)

```json
{ "type": "session.ready", "sessionId": "9f2c..." }
```

Shundan keyin video va input oqimi boshlanadi.

### 5.5 `input` (monitor → PC)

```json
{
  "type": "input",
  "sessionId": "9f2c...",
  "seq": 42,
  "action": "move",
  "x": 0.5123,
  "y": 0.4781,
  "deltaX": 0,
  "deltaY": 0
}
```

| action | PC harakati |
|---|---|
| `click` | Kursor `(x,y)` ga, chap tugma down + up |
| `down` | Kursor `(x,y)` ga, chap tugma down |
| `move` | Kursor `(x,y)` ga |
| `up` | Kursor `(x,y)` ga, chap tugma up |
| `rightclick` | Kursor `(x,y)` ga, o'ng tugma down + up |
| `scroll` | Kursor `(x,y)` ga, `deltaX`/`deltaY` g'ildirak (120 = 1 notch) |
| `cancel` | Bosilgan barcha tugmalar bo'shatiladi |

Qoidalar:

- `x`, `y` — `[0,1]` oralig'ida normallashtirilgan, **tanlangan displey** (letterbox olib
  tashlangan) maydoniga nisbatan. Chegaradan tashqari qiymat rad etiladi.
- `seq` — sessiya boshidan 1 dan boshlanadigan monoton son. `seq <= lastSeq` bo'lsa —
  replay/duplicate, rad etiladi.
- `sessionId` mos bo'lishi shart.
- Tezlik: 120 hodisa/s + burst 120 (token-bucket). `up` va `cancel` **hech qachon**
  rate-limit qilinmaydi — toshqin bo'lsa ham tugma bo'shatiladi.
- Scroll uchun `|deltaX|`, `|deltaY| <= 1200`.
- PC input xabarlarini qabul qilmaydi (input faqat monitor → PC yo'nalishida).
- Radar etilgan hodisa (`seq` takrori, noto'g'ri koordinata/action) **qo'llanmaydi**, lekin
  sessiyani yopmaydi: u `rejectedInputs` hisoblagichida qayd etiladi va jurnalga yoziladi
  (`LastRejectedInputReason`). Sabab: takroriy hodisa lokal kiritish holatini buzmaydi va
  sog'lom ekran uzatish sessiyasini yopish uchun asos emas.
- **Sensor amalini lokal qo'llash xatosi** (masalan, Windows `SendInput` ni rad etsa:
  administrator oynasi faol, UIPI, bloklangan sessiya) ham sessiyani **yopmaydi**: PC
  bosilgan tugmalarni bo'shatadi, xatoni hisoblab jurnalga yozadi (`inputApplyFailures`)
  va uzatish davom etadi. Keyingi teginish yana urinib ko'riladi. Ilgari bu holat
  ekran uzatishni butunlay uzib qo'yardi (kritik nuqson, `docs/TEST_RESULTS.md` 2.12).

### 5.6 `ping` / `pong`

```json
{ "type": "ping", "timestamp": 1234567890 }
{ "type": "pong", "timestamp": 1234567890 }
```

PC har 5 s `ping` yuboradi; `timestamp` — PC'ning monoton millisekundi
(`Environment.TickCount64`). RTT = hozirgi vaqt − qaytgan timestamp (0…60 s ga cheklangan).
Android `ping` olganda darhol `pong` qaytaradi.

### 5.7 `disconnect`

```json
{ "type": "disconnect", "sessionId": "9f2c...", "reason": "user" }
```

Ikkala tomon ham yuborishi mumkin. `reason = "user"` bo'lsa PC "Monitor ulanishni uzdi"
deb ko'rsatadi. Boshqa sabablar (`app_close`, `capture_error`) xato hisoblanmaydi, lekin
matni umumiy bo'ladi.

### 5.8 `error`

```json
{ "type": "error", "code": "auth", "message": "Sessiya tokeni noto'g'ri." }
```

Hozircha faqat `auth` kodi ishlatiladi (`session.start` tokeni mos kelmasa). PC xatoni olgach
sessiyani xato bilan yopadi.

## 6. Discovery (UDP 47820)

### 6.1 `discovery.request` (PC → broadcast)

```json
{ "type": "discovery.request", "version": 1, "nonce": "A1B2C3D4E5F60708" }
```

- PC `255.255.255.255` va har bir faol interfeysning broadcast manziliga yuboradi.
- `nonce` — 8 baytli CSPRNG, hex sifatida.

### 6.2 `discovery.response` (monitor → yuboruvchiga unicast)

```json
{
  "type": "discovery.response",
  "version": 1,
  "name": "Google sdk_gphone64_x86_64",
  "model": "sdk_gphone64_x86_64",
  "port": 47821,
  "nonce": "A1B2C3D4E5F60708",
  "tlsFingerprint": "AB12...(64 hex)"
}
```

- Javob faqat so'rov yuborgan manzilga qaytariladi (broadcast emas).
- PC `nonce` mosligini, `type`, `name`, `port` (1–65535) ni tekshiradi; mos kelmasa e'tiborsiz.
- Android javob hajmi 1400 baytdan oshsa yubormaydi (MTU uchun xavfsiz chegara).
- Discovery **autentifikatsiyalanmagan**: javobni soxtalashtirish mumkin. Shuning uchun
  barmoq izi keyinchalik TLS'da qayta tekshiriladi va pairing baribir kod + foydalanuvchi
  tasdiqini talab qiladi. Discovery hech qanday sirni (kod, token) oshkor qilmaydi.

## 7. Pairing ketma-ketligi (holat mashinasi)

```text
MONITOR                                  PC
  |  kod = CSPRNG() (TTL 120 s)          |
  |                                      |
  |<------------- TCP + TLS handshake -- |
  |--------------- (ECDSA P-256) ------->|
  |                                      |
  |<------------- pair.request{code} ----|
  |  kodni tekshir (TTL, lockout)        |
  |  kodni bir martalik qil              |
  |  foydalanuvchiga oyna (90 s)         |
  |  "Qabul qilish" -> sessionId+token   |
  |-------------- pair.result ---------->|
  |                                      |
  |<------------- session.start{token} --|
  |  token mos -> session.ready -------->|
  |  video / input / ping-pong almashinuvi
```

Muhim qoidalar:

- Kod faqat TLS ichida yuboriladi (ochiq tarmoqda ko'rinmaydi).
- Kod tasdiqlash oynasi chiqishi bilanoq **bekor qilinadi** (`invalidate`), hatto rad etilsa
  ham qayta ishlatilmaydi.
- Uzilishdan keyin monitor `forceNew()` bilan yangi kod yaratadi.
- Bitta faol sessiya; ikkinchi parallel urinish `busy` oladi.
- PC sessiya obyekti (`SecureSessionClient`) bir marta pairing qiladi; qayta ulanish uchun
  yangi obyekt va yangi kod kerak.

## 8. Koordinatalarni aylantirish

1. Android `VideoLayout.fit` bilan videoni ekranga aspect nisbatini saqlab joylashtiradi.
   Chetdagi bo'sh joylar (letterbox/pillarbox) `VideoGeometry.contains` orqali aniqlanadi va
   **bar ichidagi teginish e'tiborsiz qoldiriladi**.
2. `VideoGeometry.toNormalized`:
   `nx = (x - left) / width`, `ny = (y - top) / height`, so'ng `[0,1]` ga clamp.
3. PC `CoordinateMapper.NormalizedToScreen`:
   `screenX = display.Left + round(nx * (display.Width - 1))`,
   `screenY = display.Top + round(ny * (display.Height - 1))` (`MidpointRounding.AwayFromZero`).
4. `WindowsMouseSink` ekran koordinatasini virtual desktop bo'ylab `SendInput` absolute
   koordinatasiga aylantiradi:
   `dx = round((screenX - virtualLeft) * 65535 / (virtualWidth - 1))` (clamp bilan).

Test qilingan holat: 1280×720 sintetik kadr, emulatore ekranda markazga teginish →
`x=0.5000`, `y=0.5000`; drag → 30+ `move`, `down`/`up` bilan; long-press → `rightclick`.

## 9. Uzilish, xatolar va qayta ulanish

| Holat | Xatti-harakat |
|---|---|
| PC: ikkala yo'nalish ham 15 s jim (o'qish ham, yozish ham to'xtagan) | PC sessiyani `PEER_TIMEOUT` bilan yopadi, tugmalar bo'shatiladi |
| PC: faqat kiruvchi ma'lumot 30 s kelmasa (video yozilmoqda, lekin javob yo'q) | PC sessiyani `PEER_TIMEOUT` bilan yopadi |
| PC: bitta `ping` kechikdi (Wi-Fi qayta uzatishi, GC pauzasi) | Sessiya **davom etadi**: bitta o'qish timeouti endi sessiyani yopmaydi, logga ogohlantirish yoziladi |
| PC: dastlabki TCP ulanish o'rnatilmadi | Bir marta qayta uriniladi (12 s); natija jurnalga yoziladi |
| Android 20 s hech narsa o'qimasa | Android sessiyani yopadi (`PEER_TIMEOUT`) — PC video yuborayotgan bo'lsa bu holat yuzaga kelmaydi |
| Protocol xatosi (buzilgan JSON/kadr turi) | Xato qayd etiladi; PC 20 xatodan keyin yopadi |
| Buzilgan video kadr | Tashlanadi va hisoblanadi; ketma-ket 12 tadan keyin protokol xatosi |
| Radar etilgan input (replay/bad value) | Qo'llanmaydi, hisoblanadi; sessiya davom etadi |
| `SendInput` / lokal input xatosi | Tugmalar bo'shatiladi, hisoblanadi, sessiya davom etadi |
| `cancel` / uzilish | `ReleaseAll` — bosilgan tugmalar majburiy bo'shatiladi |
| Qayta ulanish | Yangi kod + yangi tasdiqlash (avtomatik emas) |

**Nega liveness ikki tomonlama (real qurilma tuzatishi).** Real Wi-Fi tarmog'ida radio quvvat
tejash rejimi, TCP qayta uzatishlari va GC pauzalari bitta `ping`/`pong` almashinuvini bir
necha soniyaga kechiktirishi mumkin. Ilgari **har qanday** 15 soniyalik jim o'qish oynasi
sessiyani yopardi (jurnalda `OperationCanceledException` / transport xatosi ko'rinishida).
Endi PC o'qish va yozishni birga kuzatadi va sessiyani faqat haqiqiy o'lik aloqada yopadi:
15 s davomida ikki tomon ham jim bo'lsa, yoki kiruvchi ma'lumot 30 s kelmasa. Bundan tashqari har bir
bosqich (`connect`, `tls`, `pairing`, `awaiting_approval`, `starting`, `streaming`) logga
yoziladi, shuning uchun nosozlik qaysi qadamda ekani bitta qatordan aniqlanadi.

Monitor tomonida sessiya tugashi **aniq bitta hodisa** sifatida keladi: kadr tozalanadi,
immersive/landshaft rejimi o'chadi, yangi kod yaratiladi va foydalanuvchiga sabab
**lokalizatsiya qilingan matn** sifatida ko'rsatiladi. Transport qatlami sababni struktura
sifatida beradi
(`SessionEndReason`: `USER_DISCONNECT`, `PEER_DISCONNECT`, `PEER_TIMEOUT`, `PROTOCOL_ERROR`,
`TRANSPORT_ERROR`, `PEER_ERROR`, `APP_CLOSED`), matn esa `strings.xml` da saqlanadi.

## 10. Versiyalash va moslik

- `protocolVersion` / discovery `version` maydonlari mavjud.
- `pair.request` versiyasi mos kelmasa monitor `protocol_mismatch` qaytaradi.
- Discovery javobida boshqa versiya bo'lsa, PC monitor nomini ko'rsatadi, lekin "boshqa
  protokol versiyasi" ogohlantirishi bilan; ulanish urinishi rad etiladi.
- Wire format o'zgarsa versiya oshiriladi; maydon qo'shish esa orqaga mos bo'lishi uchun
  noma'lum maydonlarni e'tiborsiz qoldirish tamoyiliga tayanadi.

## 11. Tahdid modeli (haqiqiy himoya darajasi)

| Tahdid | Himoya | Cheklov |
|---|---|---|
| Tarmoqni tinglash (sniffing) | Video/control TLS 1.2/1.3 ichida | TLS buzilmasa, kontent ko'rinmaydi |
| Kodni brute-force qilish | 6 raqam, 120 s TTL, 5 urinish → 30 s blok, bir martalik | Onlayn urinishlar sekin, ammo kod fazosi 900 000 |
| Kodni ushlab olish | Kod faqat TLS ichida; qisqa umr; bir martalik | Agar TLS MITM bo'lsa, kod ham ochiladi |
| Ruxsatsiz ulanish | Monitor foydalanuvchisi "Qabul qilish" ni bosishi shart | Foydalanuvchi xato qaror qabul qilishi mumkin |
| Soxta discovery javobi | TLS barmoq izi discovery qiymatiga qarshi tekshiriladi | Discovery autentifikatsiyalanmagan; MITM barmoq izini almashtirishi mumkin |
| Replay/duplicate input | Monoton `seq`, token-bucket, sessiya ID | Sessiya ichida hujumchi TLS'ni buzsa, cheklovlar qoladi |
| Input toshqini | 120/s + burst; `up`/`cancel` ustuvor | DoS to'liq bartaraf etilmaydi |
| Ekran kontentining saqlanishi | Faqat xotirada, diskka yozilmaydi, bulut yo'q | Xotiradan dump qilish OS darajasida mumkin |
| Windows'da port ochilishi | PC faqat chiquvchi mijoz | Discovery UDP broadcast (chiqish) ishlatiladi |
| Sessiya tugagach tugma bosilib qolishi | `ReleaseAll` barcha yo'llarda | `SendInput` bloklangan bo'lsa, OS baribir qo'yib yuboradi |

**Da'vo qilinmaydi:** bu protokol "LAN bo'lgani uchun xavfsiz" emas. TLS MITM, kompromatga
uchragan qurilma, root qilingan monitor yoki zararli ilova holatlari ushbu modeldan tashqarida.

## 12. Maxfiylik kafolatlari (kod bo'yicha)

- `ScreenCaptureLoop` va `GdiScreenCapture` kadrlarni faqat `MemoryStream`da kodlaydi;
  `File.Write*` chaqiruvlari yo'q.
- Android `BitmapFactory.decodeByteArray` xotirada dekodlaydi; `Bitmap.recycle()` bilan
  tozalanadi; fayl saqlanmaydi.
- Kod, session token va xususiy kalit hech qanday logga yozilmaydi (UI jurnaliga ham).
- Android `allowBackup="false"`, `usesCleartextTraffic="false"`.
- Yozib olish (recording) funksiyasi **mavjud emas**, shuning uchun "default o'chirilgan"
  degan savol tug'ilmaydi.

## 13. Kelajakdagi protokol ishlari

1. Sessiya ichida sifat parametrini yangilash (`session.update`).
2. Ixtiyoriy double-click action (`doubleclick`) — hozircha ikki `click` yuboriladi.
3. E2E shifrlash qatlami (TLS ustidan), agar sertifikat MITM riski muhim bo'lsa.
4. Discovery'ni imzolash (masalan, kod bilan hosil qilingan HMAC) — murakkablik evaziga.
