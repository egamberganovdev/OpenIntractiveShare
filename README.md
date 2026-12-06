# Open Interactive Share

Windows kompyuter ekranini (yoki alohida ochiq oynani) mahalliy Wi-Fi/LAN tarmog‘i orqali Android planshet, telefon yoki katta interaktiv doskaga (smartboard) yuqori tiniqlikda uzatuvchi va monitor teginishlarini Windows sichqonchasi boshqaruviga aylantiruvchi mahalliy ilova majmuasi.

---

## Dastur imkoniyatlari

### 1. Yuqori tiniqlik va past kechikishli tasvir oqimi
- **Sifat va FPS tanlovi:** `1440 px`, `Full HD 1920 px`, `2560 px QHD` va `Asl 4K / displey o'lchami` hamda `30 FPS` / `60 FPS` rejimlari.
- **Piksellanishsiz matn va slaydlar:** harakat to‘xtagan paytda avtomatik ravishda yo‘qotishsiz **PNG (lossless)** kadr yuboriladi — matn, jadval va kodlar 100% tiniq ko‘rinadi.
- **Tezkor kadr uzatish:** SIMD kadr farqini aniqlash, navbat bosimini boshqarish, `TCP_NODELAY`, `ArrayPool` framing va Android tomonda `ARGB_8888` `inBitmap` xotira hovuzi kechikishni minimal darajada saqlaydi.

### 2. Manbani tanlash va jonli almashtirish (Windows PC)
- **Ochiq oynani yoki to‘liq ekranni tanlash:** **Ulanish** tugmasi bosilganda *"Qaysi oynani ulashasiz?"* oynasi ochiladi (`Barchasi`, `To'liq ekran`, `Ochiq oynalar` filtrlari bilan alohida dastur, brauzer oynasi yoki to‘liq displeyni tanlash mumkin).
- **Uzatishni uzmasdan almashtirish:** jonli sessiya davomida **Oynani almashtirish** tugmasi orqali boshqa oyna yoki ekranga tez o‘tiladi.
- **Soddalashtirilgan interfeys:** ulangandan so‘ng faqat jonli oldindan ko‘rish (live preview), asosiy ko‘rsatkichlar (`FPS · ms · o'lcham · vaqt`) va **Uzish** boshqaruvi ko‘rsatiladi.

### 3. Android monitor va katta ekranlar (`sw600dp`)
- **Moslashuvchan zamonaviy interfeys:** telefonlar hamda katta planshet / interaktiv doskalar uchun alohida ikki ustunli ko‘rinish.
- **Xalaqitsiz to‘liq ekran rejimi:** ekran uzatilayotganda suzuvchi boshqaruv kapsulasi 2,8 soniyada butunlay yashirinadi; qayta ochish uchun **3 barmoq bilan bosing**, ekranning yuqori markaziy chetiga teging yoki **Orqaga** tugmasini bosing.
- **Taqdimot va kutish vositalari:** jonli **Lazer ko‘rsatkich**, tezkor **O‘ng klik**, kutish rejimida yozish/chizish uchun **Tezkor doska**, jonli soat va **Nusxalash / Yangi kod** tugmalari.

### 4. Sensorli boshqaruv (Touch-to-Mouse)
- **Tap** → chap klik, **ushlab sudrash** → drag/tanlash, **uzoq bosish** → o‘ng klik, **2 barmoq** → aylantirish (scroll).
- Boshqaruv uzilganda bosilgan sichqoncha tugmalari avtomatik bo‘shatiladi.

### 5. Xavfsizlik va maxfiylik (100% mahalliy LAN)
- **Bir martalik 6 xonali kod:** CSPRNG (`SecureRandom`) bilan yaratiladi, `120 soniya` amal qiladi; 5 ta xato urinishda `30 soniya` bloklanadi.
- **Ikki tomonlama tasdiq:** kod kiritilgach monitor ekranida **Qabul qilish / Rad etish** oynasi chiqadi.
- **TLS 1.2/1.3 shifrlash:** Android monitor har ishga tushganda o‘z-o‘zini imzolagan ECDSA P-256 sertifikat yaratadi va SHA-256 barmoq izi tekshiriladi.
- **Bulutsiz va kiruvchi portsiz:** ekran kadrlari diskka yozilmaydi, internetga chiqmaydi; Windowsda kiruvchi firewall porti ochilmaydi va administrator huquqi (`asInvoker`) talab qilinmaydi.

---

## Tizim talablari

| Qism | Talab |
|---|---|
| **Windows PC (ishlab chiqish / build)** | Windows 10/11 x64, [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) |
| **Android build** | [JDK 17+](https://adoptium.net/), [Android Studio / SDK](https://developer.android.com/studio) (`SDK Platform 36`, `Build-Tools 36.x`, `Platform-Tools`) |
| **Android qurilma (ijro)** | Android 8.0+ (`minSdk = 26`, `targetSdk = 36`) |
| **Installer (ixtiyoriy)** | [Inno Setup 6](https://jrsoftware.org/isinfo.php) |
| **Tarmoq** | Kompyuter va monitor bir xil Wi-Fi yoki LAN tarmog‘ida (`AP isolation` o‘chirilgan bo‘lishi kerak) |

---

## Yuklab olish va muhitni tekshirish

### 1. Repozitoriyni yuklab olish

```bash
git clone https://github.com/egamberganovdev/OpenIntractiveShare.git
cd OpenIntractiveShare
```

### 2. Qurish vositalarini tekshirish (Windows)

```bat
check_environment.bat
```

Agar biror SDK yoki vosita yetishmasa, rasmiy yuklash manbalari va `ANDROID_HOME` sozlamasi bo‘yicha yo‘riqnoma uchun quyidagini ishga tushiring (`setup.bat` tizimga avtomatik o‘zgartirish kiritmaydi):

```bat
setup.bat
```

`ANDROID_HOME` muhit o‘zgaruvchisini sozlash (namuna):

```bat
setx ANDROID_HOME "%LOCALAPPDATA%\Android\Sdk"
```

---

## Qurish bosqichlari (Build)

### 1-usul: Hammasini birdan qurish (tavsiya etiladi)

```bat
build_all.bat
```

Skript avval muhitni tekshiradi, so‘ng Windows PC ilovasini `dist\pc\` papkasiga va Android APK fayllarini `dist\android\` papkasiga yig‘adi.

### 2-usul: Windows PC klientini alohida qurish

```bat
build_pc.bat
```

Yoki qo‘lda (Windows / Linux cross-publish):

```bash
dotnet publish src/pc-client/OpenInteractiveShare.Pc/OpenInteractiveShare.Pc.csproj ^
  -c Release -r win-x64 --self-contained true -p:EnableWindowsTargeting=true -o dist/pc
```

Natija: `dist\pc\OpenInteractiveShare.exe` (self-contained papka, foydalanuvchi kompyuterida .NET 10 Desktop Runtime o‘rnatish shart emas).

#### Ixtiyoriy: Windows Installer yaratish

```bat
build_pc.bat
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" scripts\installer\OpenInteractiveShare.iss
```

Natija: `dist\installer\OpenInteractiveShare-Setup-1.0.0.exe`.

### 3-usul: Android APK ni alohida qurish

#### Sinov (Debug) va imzosiz Release APK

```bat
build_android.bat
```

Natijalar `dist\android\` papkasiga saqlanadi:
- `OpenInteractiveShare-monitor-debug.apk` — darhol o‘rnatish va sinash uchun tayyor.
- `OpenInteractiveShare-monitor-release-unsigned.apk` — imzolanmagan (kalit berilmagan bo‘lsa).

#### Production uchun imzolangan Release APK

Bir marta keystore yarating (kalit faylini repozitoriyga qo‘shmang):

```bat
keytool -genkeypair -v -keystore C:\keys\openinteractive.jks ^
  -alias openinteractive -keyalg RSA -keysize 2048 -validity 10000 -storetype JKS
```

So‘ng muhit o‘zgaruvchilarini berib qurishni ishga tushiring:

```bat
set OIS_KEYSTORE=C:\keys\openinteractive.jks
set OIS_KEYSTORE_PASSWORD=<keystore_paroli>
set OIS_KEY_ALIAS=openinteractive
set OIS_KEY_PASSWORD=<kalit_paroli>
build_android.bat
```

Natija: `dist\android\OpenInteractiveShare-monitor-release.apk`.

*(Linuxda qo‘lda qurish: `cd src/android-monitor && ./gradlew :app:assembleRelease :app:assembleDebug --no-daemon --console=plain`)*

---

## O‘rnatish va ishga tushirish

### 1. Android monitoriga o‘rnatish

USB debugging yoqilgan qurilmani ulang va quyidagini bajaring:

```bat
install_android.bat
```

Skript mavjud bo‘lsa imzolangan `release.apk` ni, aks holda `debug.apk` ni `adb` orqali o‘rnatadi.

**Simsiz (Wi-Fi) orqali ADB o‘rnatish (Android 11+):**

```bat
adb pair <ip>:<pairing_port> <pairing_kodi>
adb connect <ip>:<port>
install_android.bat
```

Yoki qo‘lda:

```bat
adb install -r dist\android\OpenInteractiveShare-monitor-debug.apk
adb shell am start -n uz.openinteractive.share/.MainActivity
```

### 2. Windows PC ilovasini ishga tushirish

```bat
run_pc.bat
```

Yoki to‘g‘ridan-to‘g‘ri `dist\pc\OpenInteractiveShare.exe` faylini oching (`run_pc.bat` tayyor EXE topilmasa `dotnet run` bilan manbadan ishga tushiradi).

### 3. Ulanish tartibi

1. Android monitorda **Open Interactive Share** ilovasini oching — ekranda **6 xonali kod** va **120 soniyalik** taymer ko‘rinadi.
2. Windows PC dasturida **Qidirish** orqali monitorni tanlang (yoki *Qo'lda IP / port kiritish* bo‘limiga monitor IP manzili va `47821` portini yozing).
3. Monitor ekranidagi 6 xonali kodni kiriting va **Ulanish** tugmasini bosing.
4. Ochilgan *"Qaysi oynani ulashasiz?"* oynasidan to‘liq ekran yoki kerakli dastur/brauzer oynasini, sifat rejimi va FPS ni tanlab **Uzatishni boshlash** tugmasini bosing.
5. Android monitor ekranida chiqqan so‘rovda **Qabul qilish** tugmasini bosing — ekran uzatish va sensorli boshqaruv boshlanadi.

---

## Tarmoq va portlar

| Port | Protokol | Tomon | Vazifa |
|---|---|---|---|
| `47820/UDP` | UDP broadcast | Android tinglaydi, PC yuboradi | LAN ichida monitorlarni avtomatik topish |
| `47821/TCP` | TLS 1.2 / 1.3 | Android server, PC chiquvchi mijoz | Tasvir oqimi, kod tekshiruvi va sensorli boshqaruv |

---

## Testlarni ishga tushirish

```bat
test_all.bat
```

Qo‘lda alohida ishga tushirish:

```bash
dotnet test tests/protocol-tests/OpenInteractiveShare.Protocol.Tests/OpenInteractiveShare.Protocol.Tests.csproj -c Release
dotnet test tests/pc-tests/OpenInteractiveShare.Pc.Core.Tests/OpenInteractiveShare.Pc.Core.Tests.csproj -c Release
dotnet run --project tests/integration/OpenInteractiveShare.TestHarness/OpenInteractiveShare.TestHarness.csproj -c Release
cd src/android-monitor && ./gradlew :app:testDebugUnitTest --no-daemon --console=plain
```

---

## Loyiha tuzilishi

```text
OpenInteractiveShare/
├── src/
│   ├── pc-client/
│   │   ├── OpenInteractiveShare.Pc/       # WPF UI, manba tanlash, ekran capture, SendInput
│   │   └── OpenInteractiveShare.Pc.Core/  # TLS mijoz, navbat, kashfiyot, kiritish siyosati
│   ├── android-monitor/                   # Kotlin monitor ilovasi (phone + sw600dp smartboard)
│   └── shared-protocol/                   # Umumiy binary/JSON wire protokol
├── tests/
│   ├── protocol-tests/                    # Protokol unit testlari
│   ├── pc-tests/                          # PC core va TLS peer testlari
│   └── integration/                       # Loopback harness va emulator E2E vositalari
├── scripts/installer/                     # Inno Setup installer skripti
├── docs/                                  # Texnik hujjatlar
├── check_environment.bat / setup.bat      # Muhit tekshiruvi
├── build_all.bat / build_pc.bat / build_android.bat
├── install_android.bat / run_pc.bat / test_all.bat
└── dist/                                  # Qurilgan PC EXE va Android APK chiqish papkasi
```

---

## Qo‘shimcha hujjatlar

- [Arxitektura](docs/ARCHITECTURE.md)
- [Protokol spetsifikatsiyasi](docs/PROTOCOL.md)
- [Batafsil build va o‘rnatish qo‘llanmasi](docs/BUILD_AND_INSTALL.md)
- [Qurilma mosligi](docs/DEVICE_COMPATIBILITY.md)
- [Muammolarni bartaraf etish](docs/TROUBLESHOOTING.md)
- [Test natijalari](docs/TEST_RESULTS.md)
