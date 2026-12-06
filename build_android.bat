@echo off
rem Build the release APK and an installable debug APK, then copy both into dist\android.
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" >nul 2>nul
if errorlevel 1 (
    echo [FAIL] Cannot enter the project directory.
    exit /b 1
)

if not defined ANDROID_HOME if defined ANDROID_SDK_ROOT set "ANDROID_HOME=%ANDROID_SDK_ROOT%"
if not defined ANDROID_HOME if exist "%LOCALAPPDATA%\Android\Sdk" set "ANDROID_HOME=%LOCALAPPDATA%\Android\Sdk"
if not defined ANDROID_HOME (
    echo [FAIL] ANDROID_HOME is not set. Install the Android SDK or set ANDROID_HOME.
    popd
    exit /b 1
)
if not exist "%ANDROID_HOME%" (
    echo [FAIL] ANDROID_HOME does not exist: %ANDROID_HOME%
    popd
    exit /b 1
)

where java >nul 2>nul
if errorlevel 1 (
    echo [FAIL] java was not found on PATH. Install JDK 17 or newer.
    popd
    exit /b 1
)

if not exist "src\android-monitor\gradlew.bat" (
    echo [FAIL] Missing src\android-monitor\gradlew.bat.
    popd
    exit /b 1
)

if not exist "dist\android" mkdir "dist\android"
if errorlevel 1 (
    echo [FAIL] Cannot create dist\android.
    popd
    exit /b 1
)

rem Remove previous output names so a failed build cannot be mistaken for a new artifact.
if exist "dist\android\OpenInteractiveShare-monitor-release.apk" del /q "dist\android\OpenInteractiveShare-monitor-release.apk"
if exist "dist\android\OpenInteractiveShare-monitor-release-unsigned.apk" del /q "dist\android\OpenInteractiveShare-monitor-release-unsigned.apk"
if exist "dist\android\OpenInteractiveShare-monitor-debug.apk" del /q "dist\android\OpenInteractiveShare-monitor-debug.apk"

pushd "src\android-monitor"
if errorlevel 1 (
    echo [FAIL] Cannot enter src\android-monitor.
    popd
    popd
    exit /b 1
)

echo Building Android monitor (Release and Debug)...
call gradlew.bat :app:assembleRelease :app:assembleDebug --no-daemon --console=plain
if errorlevel 1 (
    echo.
    echo [FAIL] Android build failed. No APK was copied into dist\android.
    popd
    popd
    exit /b 1
)

set "RELEASE_APK="
set "RELEASE_NAME="
set "RELEASE_UNSIGNED=0"
if exist "app\build\outputs\apk\release\app-release.apk" (
    set "RELEASE_APK=app\build\outputs\apk\release\app-release.apk"
    set "RELEASE_NAME=OpenInteractiveShare-monitor-release.apk"
)
if not defined RELEASE_APK if exist "app\build\outputs\apk\release\app-release-unsigned.apk" (
    set "RELEASE_APK=app\build\outputs\apk\release\app-release-unsigned.apk"
    set "RELEASE_NAME=OpenInteractiveShare-monitor-release-unsigned.apk"
    set "RELEASE_UNSIGNED=1"
)

if not defined RELEASE_APK (
    echo [FAIL] Release APK was not found under app\build\outputs\apk\release.
    popd
    popd
    exit /b 1
)

copy /y "%RELEASE_APK%" "..\..\dist\android\%RELEASE_NAME%" >nul
if errorlevel 1 (
    echo [FAIL] Could not copy the release APK to dist\android.
    popd
    popd
    exit /b 1
)

set "DEBUG_APK=app\build\outputs\apk\debug\app-debug.apk"
if exist "%DEBUG_APK%" (
    copy /y "%DEBUG_APK%" "..\..\dist\android\OpenInteractiveShare-monitor-debug.apk" >nul
    if errorlevel 1 (
        echo [FAIL] Could not copy the debug APK to dist\android.
        popd
        popd
        exit /b 1
    )
)

if not exist "..\..\dist\android\%RELEASE_NAME%" (
    echo [FAIL] Copied release APK is missing.
    popd
    popd
    exit /b 1
)

echo.
echo [ OK ] Android build completed.
for %%F in ("..\..\dist\android\%RELEASE_NAME%") do echo        Release: %%~fF  ^(%%~zF bytes^)
if exist "..\..\dist\android\OpenInteractiveShare-monitor-debug.apk" (
    for %%F in ("..\..\dist\android\OpenInteractiveShare-monitor-debug.apk") do echo        Debug:   %%~fF  ^(%%~zF bytes^)
)
if "%RELEASE_UNSIGNED%"=="1" (
    echo.
    echo [WARN] The release APK is UNSIGNED and cannot be installed as-is.
    echo        Set OIS_KEYSTORE, OIS_KEYSTORE_PASSWORD, OIS_KEY_ALIAS and
    echo        OIS_KEY_PASSWORD, then rebuild to produce a signed release APK.
    echo        The debug APK is debug-signed and is suitable only for testing.
) else (
    echo        Release APK is signed.
)

popd
popd
exit /b 0
