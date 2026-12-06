@echo off
rem Run all automated tests that are available on this machine.
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" >nul 2>nul
if errorlevel 1 (
    echo [FAIL] Cannot enter the project directory.
    exit /b 1
)

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [FAIL] dotnet was not found. Install the .NET 10 SDK.
    popd
    exit /b 1
)

echo ============================================================
echo  1/4 Protocol unit tests
echo ============================================================
dotnet test "tests\protocol-tests\OpenInteractiveShare.Protocol.Tests\OpenInteractiveShare.Protocol.Tests.csproj" -c Release --nologo
if errorlevel 1 goto :failed

echo.
echo ============================================================
echo  2/4 PC core tests (real TLS loopback)
echo ============================================================
dotnet test "tests\pc-tests\OpenInteractiveShare.Pc.Core.Tests\OpenInteractiveShare.Pc.Core.Tests.csproj" -c Release --nologo
if errorlevel 1 goto :failed

echo.
echo ============================================================
echo  3/4 Loopback integration harness
echo ============================================================
dotnet run --project "tests\integration\OpenInteractiveShare.TestHarness\OpenInteractiveShare.TestHarness.csproj" -c Release
if errorlevel 1 goto :failed

echo.
echo ============================================================
echo  4/4 Android JVM unit tests
echo ============================================================
if not defined ANDROID_HOME if defined ANDROID_SDK_ROOT set "ANDROID_HOME=%ANDROID_SDK_ROOT%"
if not defined ANDROID_HOME if exist "%LOCALAPPDATA%\Android\Sdk" set "ANDROID_HOME=%LOCALAPPDATA%\Android\Sdk"
if not defined ANDROID_HOME (
    echo [FAIL] ANDROID_HOME is not set; Android unit tests cannot run.
    goto :failed
)

pushd "src\android-monitor"
call gradlew.bat :app:testDebugUnitTest --no-daemon --console=plain
set "GRADLE_RESULT=%ERRORLEVEL%"
popd
if not "%GRADLE_RESULT%"=="0" goto :failed

echo.
echo [ OK ] All automated tests passed.
echo Note: this does not cover Windows GDI capture/SendInput or physical monitor hardware.
popd
exit /b 0

:failed
echo.
echo [FAIL] Automated tests failed. See the output above.
popd
exit /b 1
