# Muammolarni bartaraf etish — Open Interactive Share

Bu hujjat haqiqiy kod va test natijalariga asoslangan. Windows EXE va real Android interaktiv
monitor paneli hali sinalmagan; quyidagi Windows/monitor bo'limlari ehtimoliy sabablarni
tushuntiradi, lekin ularning har biri qurilmada tasdiqlanishi kerak.

## 0. Tez tekshirish ro'yxati

1. PC va monitor **bir xil** Wi-Fi/LAN tarmog'ida (guest tarmoq yoki "AP isolation" emas).
2. Monitor ilovasi ochiq, kod ko'rinib turadi va taymer tugamagan.
3. PC'da to'g'ri IP va `47821` port kiritilgan (discovery topmasa — qo'lda).
4. Monitor ekranida tasdiqlash oynasi chiqadi va **Qabul qilish** bosiladi.
5. Ikkala dasturni ham qayta ishga tushirib, yangi kod bilan qayta urinib ko'ring.

## 1. Monitor topilmayapti (discovery ishlamaydi)

**Belgilar:** "Qidirish" natijasi bo'sh, "Monitor topilmadi" xabari.

**Sabablar va yechimlar:**

| Sabab | Yechim |
|---|---|
| Monitor va PC turli tarmoqda (masalan, 2.4 GHz vs 5 GHz VLAN) | Ikkalasini bir xil SSID/tarmoqqa ulang |
| Guest Wi-Fi / AP isolation mijozlar orasidagi trafikni to'sadi | Asosiy tarmoqqa o'ting yoki router sozlamasida isolationni o'chiring |
| Windows'da UDP broadcastni bloklaydigan uchinchi tomon firewall | Firewall sozlamasida `OpenInteractiveShare.exe` uchun **chiquvchi** UDP 47820 ga ruxsat bering |
| VPN faol (masalan, korporativ VPN) butun trafikni yo'naltiradi | Sinovdan oldin VPN ni vaqtincha o'chiring |
| Kompyuterda bir nechta tarmoq interfeysi (Ethernet + Wi-Fi + virtual) | Faqat bitta interfeysni faol qoldiring yoki IP ni qo'lda kiriting |
| Router broadcastni umuman o'tkazmaydi | IP ni qo'lda kiriting — bu asosiy zaxira yo'l |

**Muhim:** Windows'da **kiruvchi** port ochish kerak emas. PC faqat chiqadi; firewall'ga
kiruvchi qoida qo'shish odatda zarar qilmaydi, lekin **talab ham qilinmaydi**.

Qo'lda ulanish: monitor ekranidagi Wi-Fi qatorida IP ko'rsatiladi (`Wi-Fi: 192.168.x.x ·
Port 47821`). PC'da shu IP va portni kiriting.

## 2. "TCP ulanish o'rnatilmadi" / "Monitor javob bermadi"

PC xabarlari (kod bo'yicha):

Har bir xato **bosqich** bilan birga yoziladi: `Ulanish xatosi (tls bosqichida): …`.
Bosqichlar: `connect` (TCP), `tls` (handshake), `pairing` (kod tekshiruvi),
`awaiting_approval` (foydalanuvchi tasdiqlashi), `starting` (`session.start` → `session.ready`),
`streaming`.

| Xabar (bosqich) | Ma'nosi | Nima qilish |
|---|---|---|
| "TCP ulanish o'rnatilmadi (connect)…" | TCP ochilmadi (8 s, qayta urinish 12 s) | IP/port, bir xil tarmoq, monitor ilovasi va 47821-portni tekshiring |
| "TCP ulanish vaqti tugadi" | Birinchi urinish ham, qayta urinish ham ochilmadi | Monitor Wi-Fi quvvat tejashda yoki signal past; panelni quvvatga ulang |
| "TLS handshake vaqti tugadi (tls)" | Handshake 10 s ichida tugamadi | Monitor band yoki tarmoq sekin; qayta urinib ko'ring |
| "TLS handshake amalga oshmadi (tls)" | Sertifikat/handshake muammosi | Monitorda "Yangi kod" bosing, PC'da ro'yxatni qayta qidiring |
| "TLS sertifikat barmoq izi discovery javobiga mos emas…" | Monitor ilovasi qayta ishga tushgan (yangi sertifikat) | Ro'yxatni qayta qidiring yoki IP bilan qayta ulaning |
| "Kod tekshiruvi uchun javob kelmadi (pairing)" | `pair.result` kelmadi | Monitorda kod amaldaligini tekshiring, yangi kod oling |
| "Monitor 90 soniya ichida ulanishni tasdiqlamadi (awaiting_approval)" | Tasdiqlash oynasi bosilmagan | Monitorda **Qabul qilish** ni bosing |
| "Monitor sessiya boshlanishini tasdiqlamadi (starting)" | `session.ready` kelmadi (30 s) | Monitor ekrani yoniqmi va ilova faolmi; qayta urinib ko'ring |
| "Protokol versiyalari mos emas…" | Bir tomon eski | Ikkala tomonni ham qayta build qiling |
| "Monitorda boshqa faol sessiya bor…" | `busy` | Monitorda avvalgi sessiyani uzing yoki ilovani qayta oching |

**"Video uzatish to'xtadi (transport xatosi)" sessiya boshlanishidanoq.** Ilgari bu xato
navbatdagi ruxsat/element nomuvofiqligi tufayli `InvalidOperationException: Queue empty.`
bilan chiqardi (tuzatilgan). Endi jurnalda aniq sabab ko'rinadi:

| Jurnal qatori | Ma'nosi |
|---|---|
| `Sessiya tugadi: Video uzatish to'xtadi (transport xatosi). (InvalidOperationException: …)` | TLS yozish bosqichidagi lokal holat xatosi; `Sessiya diagnostikasi:` qatorida kadr/navbat raqamlari bo'ladi |
| `Sessiya diagnostikasi: frame=N bytes=M queued=… inboundGapMs=… outboundGapMs=…` | `frame` juda kichik bo'lsa — transport monitor tomonidan yopilgan; `queued`/`dropped` navbat holatini ko'rsatadi |
| `Video yozish sessiya boshlanishidanoq muvaffaqiyatsiz bo'ldi (transport monitor tomonidan yopilgan bo'lishi mumkin).` | Monitor sessiya boshlangach aloqani yopdi — monitordagi `OIS-Net`/`OIS-Crash` qatorlarini tekshiring |
| `Sessiya diagnostikasi: invalid=N` | Buzyoq (o'lcham/sifat) kadrlar manbada rad etilgan; capture sozlamalarini tekshiring |

**Sessiya o'rtasida uzilish (transport / `OperationCanceledException`).** Ilgari bitta
kechikkan `ping` yoki 15 soniyalik jim o'qish sessiyani yopardi; endi PC o'qish va yozishni
birga kuzatadi va faqat haqiqiy o'lik aloqada yopadi:

- jurnalda `Monitor 15 s dan beri javob bermadi (video yozilmoqda, javob kutilmoqda); sessiya davom etmoqda.` —
  bu **ogohlantirish**, sessiya davom etadi (Wi-Fi qayta uzatishi yoki monitor sekinligi);
- `Sessiya tugadi: Monitor bilan aloqa vaqti tugadi [peer_timeout]` — haqiqiy uzilish:
  monitor o'chgan, Wi-Fi uzilgan yoki ilova yopilgan;
- monitor tomonda 20 s hech narsa o'qilmasa u o'zi yopadi (`session_end_timeout`).

Tekshirish (Android tomonda):

```bash
adb shell getprop ro.build.version.release      # Android versiyasi
adb shell ip addr show wlan0                    # IP manzil
adb logcat -s OIS-Stats:I OIS-Session:I AndroidRuntime:E
```

Android ilovasida xato bo'lsa, `inlineStatus` va toast xabari ko'rsatiladi. Sessiya davomida
`OIS-Session: Wi-Fi high-performance lock acquired/released` qatorlari radio quvvat tejash
rejimiga tushib qolmaslik uchun ushlangan lockni ko'rsatadi.

## 3. Kod bilan bog'liq muammolar

| Xabar (PC) | Sabab | Yechim |
|---|---|---|
| "Kod xato…" | Noto'g'ri kod kiritilgan | Monitor ekrandagi amaldagi kodni qayta o'qing |
| "Kodning 120 soniyalik muddati tugagan…" | Kod eskirgan | Monitorda **Yangi kod** ni bosing |
| "Juda ko'p xato urinish. Monitor 30 soniya bloklangan…" | 5 xato | 30 s kuting; yangi kod avtomatik yaratiladi |
| "Monitor 90 soniya ichida ulanishni tasdiqlamadi…" | Tasdiqlash bosilmagan | Monitor ekranini tekshiring va **Qabul qilish** ni bosing |
| "Monitor foydalanuvchisi ulanishni rad etdi…" | **Rad etish** bosilgan | Qaytadan urinib ko'ring (yangi kod bilan screenshotni emas, kodni kiriting) |

Kod **bir martalik**: tasdiqlash oynasi chiqqan zahoti u bekor qilinadi. Rad etilsa ham o'sha
kod qayta ishlamaydi — yangisini oling.

## 4. Video ko'rinmayapti yoki qotib qolgan

| Belgilar | Sabab | Yechim |
|---|---|---|
| Monitor qora ekran, "Kadrlar kutilmoqda…" | PC capture ishlamayapti yoki tarmoq juda sekin | PC jurnalini tekshiring; sifat rejimini "Tezkor — 960 px" qiling |
| Kadrlar keladi, lekin past FPS | CPU/tarmoq chegarasi | Sifatni pasaytiring, 30 FPS tanlang, Wi-Fi 5 GHz ga o'ting |
| Kadrlar tez-tez tashlanadi (`Tushirilgan kadr`) | Monitor dekodlashga ulgurmayapti | Sifat/o'lchamni pasaytiring; boshqa og'ir ilovalarni yoping |
| Rasm cho'zilgan/buzilgan | Aspect nisbat mos kelmagan | Bu holda PC'da boshqa displey tanlang; muammo bo'lsa hisobot qiling |
| Sessiya 15 s ichida uziladi | Heartbeat javobsiz | Tarmoq barqarorligini tekshiring (Wi-Fi roaming, quvvat tejash) |

Android statistikasi (`FPS (o'lchangan)`, `Mbit/s`, `Tushirilgan kadr`) real o'lchovdir;
PC'dagi FPS ham real o'lchov, lekin **capture** tsikli kadr/s ni ko'rsatadi, tarmoqdan
kelganini emas.

Sifat rejimlari (`MainWindow.xaml.cs`):

| Rejim | Maksimal o'lcham | Sifat oralig'i |
|---|---|---|
| Tezkor | 960 px | 30–70 |
| Balanslangan (standart) | 1280 px | 40–82 |
| Sifatli | 1920 px | 45–88 |
| To'liq displey | 7680 px (chegara) | 50–90 |

## 5. Teginish (touch) / sensor amallari ishlamayapti

| Belgilar | Sabab | Yechim |
|---|---|---|
| Video bor, teginish javob yo'q | Sessiya faol emas yoki uzilgan | "Boshqaruv uzatilmadi" toast chiqsa — qayta ulaning |
| Teginish noto'g'ri joyga tushadi | Letterbox, boshqa displey yoki DPI | PC'da uzatilayotgan displey bilan mos displey tanlanganiga ishonch hosil qiling |
| Chap tugma "bosilib qolgan" | Sessiya tugadi, lekin OS holati eski | PC'da **Uzish** ni bosing yoki ilovani yopib qayta oching; kod odatda bo'shatadi |
| O'ng klik ishlamaydi | Uzoq bosish sezilmadi | Uzoqroq bosing yoki ekrandagi **O'ng klik** tugmasidan foydalaning |
| Scroll ishlamaydi | Ikki barmoq harakati juda kichik | Barmoqlarni kattaroq masofaga suring (36 dp = 1 notch) |
| Sensor amali PC'da bajarilmaydi, **lekin video uzatish davom etadi** | Windows in'ektsiyani rad etdi (`SendInput` = 0): UAC/administrator oynasi faol, sessiya bloklangan yoki xavfsiz ish stoli | PC jurnalida `Sensor amali qo'llanmadi (...)` yozuvini ko'ring; administrator oynani yoping va qayta teginib ko'ring. **Sessiyani qayta ulash shart emas** va uzish tavsiya etilmaydi: oldingi versiyalarda bu holat sessiyani butunlay uzardi (tuzatildi). |
| Sensor amali "kechikadi" | Monitor yoki PC band, navbat to'la | Diagnostikada `renderMs` va navbatni ko'ring; sifat rejimini pasaytiring |

Koordinata xatosi bo'lsa: monitorda video atrofidagi qora chiziqlar (**letterbox**) ichiga
teginish e'tiborsiz qoladi — bu ataylab shunday. Video bilan qoplangan hudud ichida bosing.

Kutilmagan uzilish bo'lsa, monitor ekranidagi xabar `SessionEndReason` ga qarab jurnalga
yoziladi (`session_end_user`, `session_end_peer`, `session_end_timeout`, …); bu qiymat
transport qatlamidan keladi va kodda matn sifatida saqlanmaydi.

## 6. Windows'ga xos muammolar (qurilmada tasdiqlanishi kerak)

| Muammo | Sabab | Yechim |
|---|---|---|
| Capture qora kadr beradi | DRM/himoyalangan kontent, qulflangan ekran yoki RDP sessiyasi | Oddiy ish stoli oynasida sinalng; RDP/uzoq sessiyada capture ishlamaydi |
| `SendInput` xato beradi | Bloklangan desktop, UAC oynasi yoki yuqori integrallik oynasi | Admin oynalarni yopib ko'ring; klient admin huquqi talab qilmaydi |
| Ko'p monitorli tizimda kursor siljiydi | DPI/koordinata mos kelmadi | FAQAT asosiy displeyni tanlab sinalng; PerMonitorV2 manifest yoqilgan |
| Dastur ochilmaydi | Publish papkasi to'liq nusxalanmagan | Butun `dist\pc` papkani nusxalang, faqat EXE ni emas |
| Antivirus EXE ni bloklaydi | Imzolanmagan binar | Ishonchli manbadan oling; zarur bo'lsa istisno qo'shing (admin ruxsati bilan) |

## 7. Build/BAT xatolari

| Skript/exit kod | Ma'no |
|---|---|
| `check_environment.bat` → 1 | Vitrina vositalari yoki fayllar yetishmayapti |
| `build_pc.bat` → 1 | `dotnet` yo'q, publish xatosi yoki EXE/DLL topilmadi |
| `build_android.bat` → 1 | `ANDROID_HOME`/`java` yo'q, Gradle xatosi, APK topilmadi yoki nusxalanmadi |
| `install_android.bat` → 1 | `adb` yo'q, qurilma yo'q/ruxsatsiz, APK yo'q yoki o'rnatish xatosi |
| `run_pc.bat` → EXE kodi | Ilova noldan farqli kod bilan tugadi |
| `test_all.bat` → 1 | Testlardan biri muvaffaqiyatsiz (birinchi xatoda to'xtaydi) |

Ko'p uchraydigan Gradle xatolari:

- `SDK location not found` → `ANDROID_HOME` o'rnatilmagan yoki noto'g'ri.
- `Unsupported class file major version` → JDK 17 emas; `JAVA_HOME` ni tekshiring.
- `platform android-36 not found` → SDK Platform 36 o'rnatilmagan.
- Release APK imzosiz → yuqoridagi `OIS_*` o'zgaruvchilari to'liq emas.

## 8. Diagnostika yig'ish (hisobot uchun)

Android:

```bash
adb devices -l
adb shell getprop ro.product.manufacturer
adb shell getprop ro.product.model
adb shell getprop ro.build.version.release
adb shell getprop ro.product.cpu.abi
adb shell wm size
adb shell wm density
adb shell dumpsys input | grep -i -m 5 touch
# Ulanish hayotiy sikli va Wi-Fi lock (sir yo'q: kod/token yozilmaydi)
adb logcat -d -s OIS-Net:I OIS-Session:I OIS-Stats:I > ois-connection.txt
adb logcat -d > logcat.txt
```

`ois-connection.txt` shu kabi qatorlarni beradi (ulanish bosqichlarini birma-bir ko'rsatadi):

```text
OIS-Net     : TLS server listening on 47821
OIS-Net     : client connected: remote=<ip> tls=TLSv1.3 cipher=TLS_AES_256_GCM_SHA384
OIS-Net     : pair.request received (pcName length=14, protocol=1)
OIS-Net     : session.ready sent (1920x1080, fpsCap=30)
OIS-Session : Wi-Fi high-performance lock acquired for the session
OIS-Net     : connection closed: reason=PEER_TIMEOUT sessionStarted=true detail=- inputFails=0
OIS-Session : Wi-Fi high-performance lock released
```

PC (Windows, PowerShell):

```powershell
Get-Content dist\pc\OpenInteractiveShare.exe -TotalCount 1  # fayl mavjudligini tekshiradi
# Ilova oynasidagi "Voqealar jurnali" ko'rinishini nusxalab saqlang
```

Hisobotda: sana/vaqt, monitor modeli va Android versiyasi, tarmoq turi (2.4/5 GHz), nima
qilingani, kutilgan natija, haqiqiy natija, PC jurnalidagi satrlar, `logcat.txt`.

## 9. Xavfsiz tiklash

1. Ikkala tomonda **Uzish** ni bosing.
2. Monitor ilovasini yopib, qayta oching (yangi sertifikat + yangi kod).
3. PC'da **Qidirish** ni qayta bosing (discovery barmoq izini yangilaydi).
4. Yangi kod bilan qaytadan ulaning.
5. Muammo qolsa, PC'da IP ni qo'lda kiriting va monitor ilovasining `inlineStatus` xabarini
   yozib oling.

Hech qachon `adb uninstall`, factory reset yoki `netsh` orqali firewall'ni butunlay
o'chirishni **ruxsatsiz** qilmang.
