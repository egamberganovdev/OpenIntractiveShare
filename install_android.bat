@echo off
rem Install the monitor APK on one authorized Android device. Never wipes data.
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" >nul 2>nul
if errorlevel 1 (
    echo [FAIL] Cannot enter the project directory.
    exit /b 1
)

set "ADB=adb"
where adb >nul 2>nul
if not errorlevel 1 goto :adb_ready

set "SDK_ROOT="
if defined ANDROID_HOME set "SDK_ROOT=%ANDROID_HOME%"
if not defined SDK_ROOT if defined ANDROID_SDK_ROOT set "SDK_ROOT=%ANDROID_SDK_ROOT%"
if not defined SDK_ROOT if exist "%LOCALAPPDATA%\Android\Sdk" set "SDK_ROOT=%LOCALAPPDATA%\Android\Sdk"
if defined SDK_ROOT if exist "%SDK_ROOT%\platform-tools\adb.exe" set "ADB=%SDK_ROOT%\platform-tools\adb.exe"

:adb_ready
"%ADB%" version >nul 2>nul
if errorlevel 1 (
    echo [FAIL] adb was not found. Install Android SDK Platform-Tools or add it to PATH.
    popd
    exit /b 1
)

echo Connected devices:
"%ADB%" devices
echo.

set "TARGET="
set "UNAUTHORIZED=0"
for /f "skip=1 tokens=1,2" %%A in ('"%ADB%" devices') do (
    if /i "%%B"=="device" if not defined TARGET set "TARGET=%%A"
    if /i "%%B"=="unauthorized" set "UNAUTHORIZED=1"
)

if defined OIS_SERIAL set "TARGET=%OIS_SERIAL%"

if not defined TARGET (
    echo [FAIL] No authorized Android device found.
    if "%UNAUTHORIZED%"=="1" (
        echo        A device is unauthorized. Unlock it and accept the USB debugging RSA prompt.
    )
    echo        Steps:
    echo          1. Enable Developer options and USB debugging on the monitor.
    echo          2. Connect USB, run "adb devices", accept the authorization prompt.
    echo          3. For wireless debugging on Android 11+, use "adb pair" and "adb connect".
    echo          4. Run this script again.
    popd
    exit /b 1
)

set "APK="
if exist "dist\android\OpenInteractiveShare-monitor-release.apk" set "APK=dist\android\OpenInteractiveShare-monitor-release.apk"
if not defined APK if exist "dist\android\OpenInteractiveShare-monitor-debug.apk" set "APK=dist\android\OpenInteractiveShare-monitor-debug.apk"
if not defined APK (
    echo [FAIL] No installable APK found in dist\android.
    echo        The release-unsigned.apk cannot be installed. Build a signed release
    echo        or use the debug APK from build_android.bat.
    popd
    exit /b 1
)

echo Installing %APK% on %TARGET% ...
"%ADB%" -s "%TARGET%" install -r "%APK%"
if errorlevel 1 (
    echo [FAIL] Installation failed. Check free storage, Android version and signing.
    popd
    exit /b 1
)

echo.
echo [ OK ] Installed. Launch it with:
echo        adb -s %TARGET% shell am start -n uz.openinteractive.share/.MainActivity
echo Note: do not use "adb uninstall" or factory reset without explicit permission.
popd
exit /b 0
