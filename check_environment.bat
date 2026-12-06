@echo off
rem Open Interactive Share - development environment checks.
rem This script never installs software and never changes system settings.
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" >nul 2>nul
if errorlevel 1 (
    echo [FAIL] Cannot enter the project directory.
    exit /b 1
)

echo ============================================================
echo  Open Interactive Share - environment check
echo ============================================================
echo Project: %CD%
echo.

set "FAILED=0"

call :check_dotnet
call :check_java
call :check_android
call :check_project_files

echo.
if "%FAILED%"=="1" (
    echo RESULT: FAILED - one or more required tools or files are missing.
    echo Run setup.bat for installation guidance.
    popd
    exit /b 1
)

echo RESULT: OK - the build prerequisites found by this script are present.
echo Note: this does not prove that a Windows EXE or Android device test will pass.
popd
exit /b 0

:check_dotnet
where dotnet >nul 2>nul
if errorlevel 1 (
    echo [FAIL] dotnet: not found on PATH.
    echo        Install the .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0
    set "FAILED=1"
    goto :eof
)

set "DOTNET_VERSION="
for /f "delims=" %%V in ('dotnet --version 2^>nul') do set "DOTNET_VERSION=%%V"
if not defined DOTNET_VERSION (
    echo [FAIL] dotnet: found, but "dotnet --version" failed.
    set "FAILED=1"
    goto :eof
)

set "DOTNET_MAJOR="
for /f "tokens=1 delims=." %%M in ("%DOTNET_VERSION%") do set "DOTNET_MAJOR=%%M"
if not "%DOTNET_MAJOR%"=="10" (
    echo [FAIL] dotnet: version %DOTNET_VERSION% found; .NET 10 SDK is required.
    echo        Install: https://dotnet.microsoft.com/download/dotnet/10.0
    set "FAILED=1"
    goto :eof
)
echo [ OK ] dotnet SDK %DOTNET_VERSION%
goto :eof

:check_java
where java >nul 2>nul
if errorlevel 1 (
    echo [FAIL] java: not found on PATH. Install JDK 17 or newer.
    echo        Suggested: Eclipse Temurin 17 or Microsoft OpenJDK 17.
    set "FAILED=1"
    goto :eof
)

set "JAVA_VERSION="
for /f "tokens=*" %%V in ('java -version 2^>^&1 ^| findstr /i "version"') do if not defined JAVA_VERSION set "JAVA_VERSION=%%V"
echo [ OK ] java: %JAVA_VERSION%
if defined JAVA_HOME (
    if not exist "%JAVA_HOME%\bin\java.exe" (
        echo [FAIL] JAVA_HOME points to a directory without bin\java.exe: %JAVA_HOME%
        set "FAILED=1"
    ) else (
        echo [ OK ] JAVA_HOME=%JAVA_HOME%
    )
) else (
    echo [WARN] JAVA_HOME is not set. Gradle normally works if java is on PATH.
)
goto :eof

:check_android
set "SDK_ROOT="
if defined ANDROID_HOME set "SDK_ROOT=%ANDROID_HOME%"
if not defined SDK_ROOT if defined ANDROID_SDK_ROOT set "SDK_ROOT=%ANDROID_SDK_ROOT%"
if not defined SDK_ROOT if exist "%LOCALAPPDATA%\Android\Sdk" set "SDK_ROOT=%LOCALAPPDATA%\Android\Sdk"

if not defined SDK_ROOT (
    echo [FAIL] Android SDK: ANDROID_HOME and ANDROID_SDK_ROOT are not set.
    echo        Install Android command-line tools and set ANDROID_HOME.
    set "FAILED=1"
    goto :eof
)
if not exist "%SDK_ROOT%" (
    echo [FAIL] Android SDK directory does not exist: %SDK_ROOT%
    set "FAILED=1"
    goto :eof
)

echo [ OK ] Android SDK: %SDK_ROOT%
if not exist "%SDK_ROOT%\platforms\android-36" (
    echo [FAIL] Android platform android-36 is missing. Install "SDK Platform 36".
    set "FAILED=1"
) else (
    echo [ OK ] Android platform 36
)
if not exist "%SDK_ROOT%\build-tools" (
    echo [FAIL] Android build-tools directory is missing.
    set "FAILED=1"
) else (
    echo [ OK ] Android build-tools present
)

if exist "%SDK_ROOT%\platform-tools\adb.exe" (
    echo [ OK ] adb: %SDK_ROOT%\platform-tools\adb.exe
) else (
    echo [WARN] adb not found under platform-tools. Required only for installing the APK.
)
goto :eof

:check_project_files
if not exist "OpenInteractiveShare.slnx" (
    echo [FAIL] Missing OpenInteractiveShare.slnx
    set "FAILED=1"
)
if not exist "src\pc-client\OpenInteractiveShare.Pc\OpenInteractiveShare.Pc.csproj" (
    echo [FAIL] Missing WPF PC project.
    set "FAILED=1"
)
if not exist "src\pc-client\OpenInteractiveShare.Pc.Core\OpenInteractiveShare.Pc.Core.csproj" (
    echo [FAIL] Missing PC core project.
    set "FAILED=1"
)
if not exist "src\shared-protocol\OpenInteractiveShare.Protocol\OpenInteractiveShare.Protocol.csproj" (
    echo [FAIL] Missing shared protocol project.
    set "FAILED=1"
)
if not exist "src\android-monitor\gradlew.bat" (
    echo [FAIL] Missing Android Gradle wrapper: src\android-monitor\gradlew.bat
    set "FAILED=1"
)
if not exist "src\android-monitor\app\build.gradle.kts" (
    echo [FAIL] Missing Android app build.gradle.kts
    set "FAILED=1"
)
if not exist "docs\PROTOCOL.md" (
    echo [WARN] docs\PROTOCOL.md is missing.
)
echo [ OK ] Required project files checked.
goto :eof
