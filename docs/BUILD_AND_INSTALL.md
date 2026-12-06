# Build va o'rnatish — Open Interactive Share

> **Holat:** PC publish papkasi Linuxda muvaffaqiyatli yaratildi; Android debug va release APK
> qurildi. Windows EXE va BAT skriptlar Windowsda **ishga tushirilmagan** (`NOT TESTED`).
> Installer **qurilmagan**. Aniq natijalar: `docs/TEST_RESULTS.md`.

## 1. Tekshirilgan muhit

Quyidagi versiyalarda barcha build va testlar bajarildi:

| Vosita | Versiya |
|---|---|
| OS (build host) | Linux (Ubuntu), kernel 7.0.0 |
| .NET SDK | 10.0.402 |
| .NET runtime | Microsoft.NETCore.App 10.0.13 |
| Java | OpenJDK 17.0.20.1 (Temurin/Ubuntu) |
| Gradle | 8.14.3 (wrapper) |
| Android SDK Platform | 36 |
| Android emulator | 37.2.12.0 |
| Emulator obrazi | Android 17 (API 37), x86_64, `Medium_Phone_API_37.0` |

Windows tomonda tavsiya etiladi: Windows 10 22H2 yoki 11 x64, .NET 10 SDK, JDK 17+,
Android SDK Platform 36 + Build-Tools 36 + Platform-Tools.

## 2. Windowsda tayyorlash

```bat
check_environment.bat     :: vositalar va fayllar mavjudligini tekshiradi
setup.bat                 :: yetishmayotgan vositalar uchun rasmiy manbalarni ko'rsatadi
```

`setup.bat` **hech narsa o'rnatmaydi** va tizim sozlamalarini o'zgartirmaydi. O'rnatishdan
oldin foydalanuvchi ruxsati talab qilinadi.

Kerakli vositalar:

- .NET 10 SDK — <https://dotnet.microsoft.com/download/dotnet/10.0>
- JDK 17+ — <https://adoptium.net/> yoki Microsoft OpenJDK
- Android SDK — <https://developer.android.com/studio>
  - SDK Platform 36
  - Build-Tools 36.x
  - Platform-Tools (`adb`)
- (Ixtiyoriy) Inno Setup 6 — <https://jrsoftware.org/isinfo.php>

`ANDROID_HOME` ni o'rnating:

```bat
setx ANDROID_HOME "%LOCALAPPDATA%\Android\Sdk"
```

## 3. PC klientini build qilish

### 3.1 Skript orqali (tavsiya)

```bat
build_pc.bat
```

Skript:

1. `dotnet` va `dist\pc` mavjudligini tekshiradi.
2. Eski `OpenInteractiveShare.exe` ni **avval o'chiradi** (eski artefakt yangi build
   ko'rinishida qolmasligi uchun).
3. `dotnet publish -c Release -r win-x64 --self-contained true -o dist\pc` ni bajaradi.
4. EXE va DLL mavjudligini tekshiradi; xatoda noldan farqli kod qaytaradi.

### 3.2 Qo'lda

```bat
dotnet publish src\pc-client\OpenInteractiveShare.Pc\OpenInteractiveShare.Pc.csproj ^
  -c Release -r win-x64 --self-contained true -p:EnableWindowsTargeting=true -o dist\pc
```

### 3.3 Linuxda cross-publish

```bash
export PATH="$HOME/.dotnet:$PATH"
dotnet publish src/pc-client/OpenInteractiveShare.Pc/OpenInteractiveShare.Pc.csproj \
  -c Release -r win-x64 --self-contained true -p:EnableWindowsTargeting=true -o dist/pc
```

### 3.4 Publish natijasi

`dist\pc\` — **self-contained papka**, bitta faylli EXE emas va installer emas:

| Ko'rsatkich | Qiymat (2026-10-20 holati) |
|---|---|
| Papka hajmi | ~171 MiB (179 709 932 bayt; diskda `du` bo'yicha ~173 MB) |
| Fayllar soni | 478 (resurs papkalari bilan), yuqori darajada 257 |
| Asosiy EXE | `dist/pc/OpenInteractiveShare.exe`, 167 424 bayt, PE32+ x86-64 GUI |
| Asosiy boshqaruv DLL | `dist/pc/OpenInteractiveShare.dll` (72 192 bayt) |
| Runtime | .NET 10 runtime papkada bor — Windowsda .NET Desktop Runtime o'rnatish **shart emas** |
| SHA-256 (EXE) | `be82b5f74800b6ab5accb0eb63b7cbe9f4dd3f7f815ecf9f92f05ff5535b63a7` |

Ishga tushirish: `dist\pc\OpenInteractiveShare.exe` yoki `run_pc.bat`.

Admin huquqi talab qilinmaydi (`asInvoker`); DPI — PerMonitorV2.

### 3.5 Installer (qurilmagan)

`scripts\installer\OpenInteractiveShare.iss` — Inno Setup 6 skripti, per-user o'rnatish
(`PrivilegesRequired=lowest`), `dist\pc\*` ni paketlaydi. Bu muhitda Inno Setup yo'q, shuning
uchun installer **kompilyatsiya qilinmagan va sinalmagan**. Windowsda:

```bat
build_pc.bat
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" scripts\installer\OpenInteractiveShare.iss
:: natija: dist\installer\OpenInteractiveShare-Setup-1.0.0.exe
```

## 4. Android monitorini build qilish

### 4.1 Skript orqali (tavsiya)

```bat
build_android.bat
```

Skript `ANDROID_HOME` va `java` ni tekshiradi, `gradlew.bat :app:assembleRelease
:app:assembleDebug --no-daemon --console=plain` ni bajaradi va APK'larni `dist\android\` ga
nusxalaydi. Release imzolangan bo'lsa `OpenInteractiveShare-monitor-release.apk`, aks holda
`OpenInteractiveShare-monitor-release-unsigned.apk` nusxalanadi.

### 4.2 Qo'lda

```bat
cd src\android-monitor
gradlew.bat :app:assembleRelease :app:assembleDebug --no-daemon --console=plain
```

Linuxda:

```bash
export JAVA_HOME=/usr/lib/jvm/java-17-openjdk-amd64
export ANDROID_HOME=$HOME/Android/Sdk
export ANDROID_SDK_ROOT=$ANDROID_HOME
cd src/android-monitor
./gradlew :app:assembleRelease :app:assembleDebug --no-daemon --console=plain
```

### 4.3 Artefaktlar

| Fayl | Hajmi | Holat |
|---|---|---|
| `dist/android/OpenInteractiveShare-monitor-debug.apk` | ~3,5 MB | Debug kaliti bilan imzolangan, **o'rnatish mumkin**, faqat sinov uchun |
| `dist/android/OpenInteractiveShare-monitor-release-unsigned.apk` | ~2,7 MB | **Imzolanmagan**, o'rnatib bo'lmaydi |

SHA-256:

```text
debug   : 7eef48f91ee8744d4902d7fce927323f569ce4a96005349558b3c18acf5620c6
release : 78737d3a9e23e5e1d4c138b1f3b97161d3551c4687edff1bd680604bc704dea8 (unsigned)
```

### 4.4 Release APK'ni imzolash (foydalanuvchi kaliti bilan)

Kalit repozitoriyga **qo'yilmaydi**. Bir marta kalit yaratiladi:

```bat
keytool -genkeypair -v -keystore C:\keys\openinteractive.jks ^
  -alias openinteractive -keyalg RSA -keysize 2048 -validity 10000 ^
  -storetype JKS
```

So'ng muhit o'zgaruvchilari bilan build qilinadi:

```bat
set OIS_KEYSTORE=C:\keys\openinteractive.jks
set OIS_KEYSTORE_PASSWORD=<parol>
set OIS_KEY_ALIAS=openinteractive
set OIS_KEY_PASSWORD=<parol>
build_android.bat
```

`build.gradle.kts` shu to'rt o'zgaruvchi to'liq bo'lsagina `release` signing config yaratadi;
aks holda APK imzosiz qoladi va skript buni aniq ogohlantiradi.

> Debug APK'ni "production release" deb atash mumkin emas: u debug kaliti bilan imzolangan.

## 5. O'rnatish

### 5.1 Android monitoriga o'rnatish

```bat
install_android.bat
```

Skript `adb` ni topadi (PATH yoki `ANDROID_HOME\platform-tools`), qurilmalarni sanaydi,
faqat **ruxsat berilgan** (`device`) qurilmaga o'rnatadi. Ruxsatsiz (`unauthorized`) yoki
qurilma topilmasa — aniq yo'riqnoma beradi va o'rnatmaydi. Hech qachon `adb uninstall`,
wipe yoki factory reset qilmaydi.

Qo'lda:

```bat
adb devices
adb install -r dist\android\OpenInteractiveShare-monitor-debug.apk
adb shell am start -n uz.openinteractive.share/.MainActivity
```

Bir nechta qurilma bo'lsa: `adb -s <serial> install -r ...` yoki `set OIS_SERIAL=<serial>`.

Simsiz debugging (Android 11+): telefonda "Wireless debugging" ni yoqing, so'ng

```bat
adb pair <ip>:<port> <pairing-kod>
adb connect <ip>:<port>
install_android.bat
```

Agar monitor "noma'lum manbalardan o'rnatish"ni so'rasa, faqat o'sha fayl uchun ruxsat
bering; Play Protect'ni butunlay o'chirmang (batafsil: `docs/DEVICE_COMPATIBILITY.md`).

### 5.2 Windows PC klientini ishga tushirish

```bat
run_pc.bat
```

Skript avval `dist\pc\OpenInteractiveShare.exe` ni ishlatadi; bo'lmasa `dotnet run` bilan
manbadan Debug rejimida ishga tushiradi. EXE noldan farqli kod bilan tugasa, sabab ko'rsatiladi.

## 6. Testlarni ishga tushirish

```bat
test_all.bat
```

Skript ketma-ket bajaradi va birinchi xatoda to'xtaydi:

1. `dotnet test tests\protocol-tests\...` — protokol unit testlari (40 ta).
2. `dotnet test tests\pc-tests\...` — PC core + real TLS peer (24 ta).
3. `dotnet run --project tests\integration\OpenInteractiveShare.TestHarness\...` — 6 ssenariyli
   loopback E2E (jumladan "sensor amali sessiyani uzmaydi" regressiyasi).
4. `gradlew.bat :app:testDebugUnitTest` — Kotlin JVM testlari (35 ta).

Alohida komandalar Linux uchun `docs/TEST_RESULTS.md` da keltirilgan.

### 6.1 Emulator E2E probe (ixtiyoriy, ishlab chiqish uchun)

```bash
adb forward tcp:47821 tcp:47821
dotnet run --project tests/integration/OpenInteractiveShare.EmulatorProbe/OpenInteractiveShare.EmulatorProbe.csproj \
  -c Release -- --code <monitor ekranidagi kod> --seconds 120
```

Probe sintetik JPEG kadrlarni yuboradi (real GDI capture emas), qabul qilingan sensor
amallarini `INPUT type=...` satrlari sifatida chop etadi va quyidagi qo'shimcha bayroqlarni
qabul qiladi: `--fps N` (kadr tezligi), `--jpeg <fayl>` (fixture), `--fail-input`
(input in'ektsiyasi xatosini simulyatsiya qiladi). Monitor ekranida tasdiqlashni qo'lda
(yoki ADB bilan) bosish kerak.

To'liq avtomatik E2E drayveri (kodni o'qish, tasdiqlash, teginish, diagnostika, crash
tekshiruvi) Linux hostda:

```bash
tests/integration/emulator-e2e.sh [--fail-input] [--fps N] [--jpeg PATH] [--seconds N]
```

Monitorning o'z FPS/kechikish diagnostikasi `adb logcat -s OIS-Stats:I` orqali o'qiladi.
Bu instrumentlar production ilova emas.

## 7. Real interaktiv monitor qurilmasida sinash

To'liq ro'yxat, umumiy talablar va xavflar: `docs/DEVICE_COMPATIBILITY.md`. Qisqa ketma-ketlik:

1. Monitor va PC ni **bir xil** Wi-Fi/LAN tarmog'iga ulang (guest/AP-isolation emas).
2. Monitor APK ni o'rnatib, ilovani oching; 6 xonali kodni yozib oling.
3. PC'da `run_pc.bat` → **Qidirish** yoki IP ni qo'lda kiriting → kodni kiriting → **Ulanish**.
4. Monitor ekranida **Qabul qilish** ni bosing.
5. Video chiqishini, so'ng tap, drag, uzoq bosish (o'ng klik), ikki barmoq scroll ni sinaling.
6. Ikkala tomonda **Uzish** ni bosing; bosilgan tugma qolib ketmasligini tekshiring.
7. Har bir natijani yozib oling; sinalmagan qadamlar `NOT TESTED` bo'lib qoladi.

## 8. Foydali joylar

| Maqsad | Joy |
|---|---|
| PC publish natijasi | `dist\pc\` |
| APK'lar | `dist\android\` |
| Installer skripti (qurilmagan) | `scripts\installer\OpenInteractiveShare.iss` |
| Protokol spetsifikatsiyasi | `docs\PROTOCOL.md` |
| Arxitektura | `docs\ARCHITECTURE.md` |
| Muammolar | `docs\TROUBLESHOOTING.md` |
| Test natijalari | `docs\TEST_RESULTS.md` |
