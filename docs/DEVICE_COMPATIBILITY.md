# Qurilma mosligi — Open Interactive Share

> **ENG MUHIM:** real Android interaktiv monitor panelida (masalan, Papirus) sensorli
> boshqaruv **SINALMAGAN** (`NOT TESTED`). Bu hujjatdagi "kutilgan" natijalar kod va emulator
> testlariga asoslangan; ular qurilmada tasdiqlanishi shart. Ilova hech qanday ishlab
> chiqaruvchiga bog'lanmagan: qurilma nomi TLS discovery javobida Android'ning o'z
> `Build.MANUFACTURER`/`Build.MODEL` qiymatlaridan olinadi.

## 1. Umumiy talablar

| Talab | Minimal | Qanday aniqlanadi |
|---|---|---|
| Android versiyasi | 8.0 (API 26) | `adb shell getprop ro.build.version.sdk` |
| Sensorli ekran | `MotionEvent` beradigan touch panel | `adb shell dumpsys input` da touch device |
| Multitouch | 2+ barmoq (scroll uchun) | `dumpsys input` da `maxPointers > 1` |
| CPU arxitekturasi | **har qanday ABI** — ilovada native kutubxona yo'q | — |
| Ekran o'lchami / DPI | har qanday; video aspect saqlanadi | `adb shell wm size`, `wm density` |
| Tarmoq | Android va PC bir LAN/Wi-Fi tarmog'ida; PC faqat chiquvchi ulanish ochadi | ilovadagi Wi-Fi qatori |
| Portlar | UDP 47820 (qidiruv, ixtiyoriy), TCP 47821 (TLS) | — |
| PC tomoni | Windows 10/11 x64 (WPF, .NET 10 self-contained) | `dist/pc/` |

Qo'shimcha ruxsatlar **yo'q**: kamera, mikrofon, saqlash, joylashuv so'ralmaydi. Ilova
`usesCleartextTraffic="false"`, `allowBackup="false"`.

Vendor-specific kod **yo'q**: ilova Android'ning standart `MotionEvent`, `SSLServerSocket` va
`DatagramSocket` API laridan foydalanadi. Qurilma nomi faqat ko'rsatish uchun ishlatiladi va
ulanish mantiqiga ta'sir qilmaydi (`DiscoveryResponder.defaultName()`).

## 2. Nima sinaldi, nima sinalmadi

| Qism | Holat | Dalil |
|---|---|---|
| Android ilovasi real APK sifatida o'rnatilishi va ishga tushishi | **PASSED** (emulator) | API 37 x86_64 emulator, debug APK |
| Video oqimi (real APK + real TLS, sintetik kadr) | **PASSED** (emulator) | 1920×1080, 30/60 FPS, `docs/TEST_RESULTS.md` 2.13 |
| Tap → chap klik | **PASSED** (emulator) | `INPUT type=click x=0.5000 y=0.5000` |
| Drag → sichqoncha harakati | **PASSED** (emulator) | 20+ `move`, `down`/`up` bilan |
| Uzoq bosish → o'ng klik | **PASSED** (emulator) | `INPUT type=rightclick` |
| Sensor amali sessiyani uzmasligi (fault injection) | **PASSED** (emulator) | `docs/TEST_RESULTS.md` 2.12 |
| Uzoq muddatli barqarorlik (45 s, 40+ sensor amali) | **PASSED** (emulator) | FPS barqaror, sessiya uzilmagan |
| Ikki barmoq scroll | **Faqat JVM unit test** | Emulator/real qurilmada gesture sinalmagan |
| Ikki marta teginish (double-click) | **NOT TESTED** | Maxsus deteksiya yo'q; ikki `click` yuboriladi |
| Real Papirus/Android panel sensor paneli | **NOT TESTED** | Qurilma mavjud emas |
| Real Windows PC + GDI capture + `SendInput` | **NOT TESTED** | Windows host mavjud emas |
| Wi-Fi LAN discovery real tarmoqda | **NOT TESTED** | Faqat lokal UDP testi va loopback |

## 3. Qurilmani aniqlash (checklist)

```bash
adb shell getprop ro.product.manufacturer     # ishlab chiqaruvchi
adb shell getprop ro.product.model            # model
adb shell getprop ro.build.version.release    # Android versiyasi (8.0+ kerak)
adb shell getprop ro.build.version.sdk        # API darajasi (26+ kerak)
adb shell getprop ro.product.cpu.abi          # CPU arxitekturasi
adb shell wm size                             # ekran o'lchami (px)
adb shell wm density                          # DPI
adb shell dumpsys input | grep -i -m 10 touch # touch qurilmalari
adb shell dumpsys display | grep -i -m 5 -E "mDisplayId|refreshRate"
```

## 4. O'rnatish

### 4.1 ADB orqali (tavsiya)

```bat
adb devices -l
install_android.bat
:: yoki qo'lda:
adb install -r dist\android\OpenInteractiveShare-monitor-debug.apk
adb shell am start -n uz.openinteractive.share/.MainActivity
```

Qurilma ruxsatsiz (`unauthorized`) bo'lsa: qurilmada "USB debugging ruxsat berilsinmi?"
oynasida **Allow** ni bosing.

### 4.2 USB'siz (fayl orqali)

1. APK ni monitorning xotirasiga ko'chiring (USB flesh, pochta o'zi-o'ziga, lokal HTTP).
2. Monitor **Sozlamalar → Xavfsizlik → Noma'lum manbalar** bo'limidan fayl menejeri yoki
   brauzerga **faqat shu fayl uchun** ruxsat bering.
3. APK ni ochib o'rnating.
4. Play Protect'ni **butunlay o'chirmang**; faqat "Install anyway" ni tanlang.

### 4.3 Debug va release farqi

| APK | O'rnatish mumkinmi? | Kim uchun |
|---|---|---|
| `OpenInteractiveShare-monitor-debug.apk` | Ha (debug kaliti) | Sinov va qurilma tekshiruvi uchun |
| `OpenInteractiveShare-monitor-release-unsigned.apk` | **Yo'q** | O'z kalitingiz bilan imzolang, keyin tarqatish uchun |

## 5. Qurilmada qo'lda sinov ro'yxati

Har bir qadam natijasini yozib oling; quyidagilar **kutilgan** natijalar (qurilmada hali
tekshirilmagan).

| # | Sinov | Kutilgan natija | Holat |
|---|---|---|---|
| 1 | Ilovani ochish | Katta 6 xonali kod, taymer 02:00 dan boshlab kamiyadi | NOT TESTED |
| 2 | Wi-Fi qatori | `Wi-Fi: <ip> · Port 47821` | NOT TESTED |
| 3 | Yangi kod | Kod o'zgaradi, taymer qayta boshlanadi | NOT TESTED |
| 4 | UDP discovery | PC ro'yxatida monitor nomi chiqadi | NOT TESTED |
| 5 | Qo'lda IP | IP kiritilganda ham ulanadi | NOT TESTED |
| 6 | Tasdiqlash oynasi | PC nomi ko'rsatiladi, Qabul/Rad tugmalari ishlaydi | NOT TESTED |
| 7 | Video | PC ekrani landshaft to'liq ekranda ko'rinadi, aspect buzilmaydi | NOT TESTED |
| 8 | Tap | PC'da chap klik aynan tegilgan nuqtada | NOT TESTED |
| 9 | Drag | PC'da sichqoncha drag (noldan boshlab) | NOT TESTED |
| 10 | Uzoq bosish | PC'da o'ng klik | NOT TESTED |
| 11 | Ikki barmoq | PC'da vertikal scroll | NOT TESTED |
| 12 | O'ng klik tugmasi | Oxirgi nuqtada o'ng klik | NOT TESTED |
| 13 | **Sensor amali uzluksiz** | Video uzatish davom etadi, sessiya yopilmaydi | NOT TESTED (emulatorda PASSED) |
| 14 | Uzish (monitor) | Sessiya yopiladi, PC tugmalarni bo'shatadi | NOT TESTED |
| 15 | Uzish (PC) | Monitor kadrni tozalaydi, yangi kod chiqadi | NOT TESTED |
| 16 | Qayta ulanish | Yangi kod bilan qayta ulanadi | NOT TESTED |
| 17 | Ekran o'chishi | Sessiya davomida `FLAG_KEEP_SCREEN_ON` tufayli o'chmaydi | NOT TESTED |
| 18 | Sessiyadan chiqqach | Landshaft/immersive o'chadi, kod ekrani qaytadi | NOT TESTED |
| 19 | Diagnostika | `adb logcat -s OIS-Stats:I OIS-Net:I` da FPS/kechikish va ulanish hayotiy sikli qatorlari ko'rinadi | NOT TESTED |

## 6. Ma'lum risklar (halol ro'yxat)

| Risk | Ehtimol | Ta'sir | Yumshatish |
|---|---|---|---|
| Qurilma Android emas (Linux/Windows/xususiy OS) | Past–o'rta | APK ishlamaydi | OS ni aniqlang; Android bo'lmasa bu APK mos emas |
| Vendor touch drayveri nostandart `MotionEvent` bermasa | Past | Tap/drag ishlamasligi mumkin | `dumpsys input` va `logcat` bilan tekshiring |
| `minSdk 26` dan past Android | Past | O'rnatib bo'lmaydi | Android versiyasini aniqlang |
| Sensorli panelda "palm rejection" yoki qo'lqop rejimi | O'rta | Uzoq bosish/scroll noto'g'ri | Qurilma sozlamalarida touch rejimini tekshiring |
| Wi-Fi quvvat tejash rejimi | O'rta | Ulanish uzilishi | Qurilmani quvvatga ulang, "Keep Wi-Fi on" ni yoqing |
| Ekran aniqligi past yoki DPI katta | O'rta | Teginish xatosi kattaroq | Kattaroq tugmalar bilan sinalng; letterbox ichida bosmang |
| Port 47821/47820 band (boshqa ilova) | Past | Server ishga tushmaydi | Idle ekranda aniq xato ko'rsatiladi; boshqa ilovani yoping |
| Qattiq batareya sozlamalari (ba'zi vendorlar) | O'rta | Fon ishlari cheklanadi | Ilova ekranda ishlaydi; "battery optimization" dan istisno qiling |
| Ilova orqa fonga o'tsa | Past | Sessiya saqlanadi, lekin UI yo'q | Ilova `onDestroy` da sessiyani yopadi; fon rejimi qo'llab-quvvatlanmaydi |

## 7. Agar ishlamasa — nima yig'ish kerak

```bash
adb logcat -c
# ilovani ishga tushiring, muammoni takrorlang, so'ng:
adb logcat -d > monitor-logcat.txt
adb logcat -d -s OIS-Stats:I OIS-Net:I OIS-Session:I > monitor-connection.txt
adb shell getprop > monitor-props.txt
adb shell dumpsys input > monitor-input.txt
```

PC tomondan: **Voqealar jurnali** matnini va holat kartasidagi xabarni nusxalab oling.
Hisobotda quyidagilarni ko'rsating:

- qurilma modeli va Android versiyasi;
- tarmoq turi va router modeli (guest tarmoqmi?);
- qaysi qadam ishladi/ishlamadi (yuqoridagi raqamlar bilan);
- video ko'rinishi va diagnostikadagi FPS/kechikish qiymatlari;
- teginish xatosi: umuman ishlamayaptimi yoki koordinata siljiganmi.

## 8. Xulosa

- Kod va emulator testlari tizimning asosiy oqimini isbotlaydi (jumladan sensor amali paytida
  sessiya uzilmasligi).
- Real interaktiv monitor panelida ishlash **kafolatlanmaydi** va **sinalmagan**.
- Eng ishonchli natija uchun: qurilmani aniqlang → debug APK o'rnating → 19 qadamli ro'yxatni
  bajaring → natijalarni hisobot qilib yuboring.
