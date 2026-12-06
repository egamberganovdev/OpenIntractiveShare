@echo off
rem Open Interactive Share - check tools and print installation guidance.
rem This script DOES NOT install anything automatically.
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" >nul 2>nul
if errorlevel 1 (
    echo [FAIL] Cannot enter the project directory.
    exit /b 1
)

call check_environment.bat
set "CHECK_RESULT=%ERRORLEVEL%"

echo.
echo ============================================================
echo  Required tools and official sources
echo ============================================================
echo  .NET 10 SDK          https://dotnet.microsoft.com/download/dotnet/10.0
echo  JDK 17 or newer      https://adoptium.net/  or Microsoft OpenJDK
echo  Android SDK tools    https://developer.android.com/studio
echo     - SDK Platform 36
echo     - Build-Tools 36.x
echo     - Platform-Tools (adb)
echo  Optional installer   https://jrsoftware.org/isinfo.php  (Inno Setup)
echo.
echo  Set ANDROID_HOME to the Android SDK directory, for example:
echo     setx ANDROID_HOME "%%LOCALAPPDATA%%\Android\Sdk"
echo.
echo  The repository does not contain SDKs, signing keys or machine paths.
echo  Ask for permission before installing system-wide software.
echo.

popd
if not "%CHECK_RESULT%"=="0" (
    echo setup.bat: prerequisites are incomplete.
    exit /b %CHECK_RESULT%
)
echo setup.bat: prerequisites look ready.
exit /b 0
