@echo off
rem Run environment checks, then build PC and Android. Stop at the first failure.
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" >nul 2>nul
if errorlevel 1 (
    echo [FAIL] Cannot enter the project directory.
    exit /b 1
)

echo ============================================================
echo  Open Interactive Share - build all
echo ============================================================
call check_environment.bat
if errorlevel 1 (
    echo.
    echo [FAIL] Environment check failed. Build stopped.
    popd
    exit /b 1
)

echo.
echo ------------------------------------------------------------
echo  Step 1/2: Windows PC client
echo ------------------------------------------------------------
call build_pc.bat
if errorlevel 1 (
    echo.
    echo [FAIL] PC build failed. Android build was not started.
    popd
    exit /b 1
)

echo.
echo ------------------------------------------------------------
echo  Step 2/2: Android monitor
echo ------------------------------------------------------------
call build_android.bat
if errorlevel 1 (
    echo.
    echo [FAIL] Android build failed.
    popd
    exit /b 1
)

echo.
echo ============================================================
echo  Build artifacts
echo ============================================================
if exist "dist\pc\OpenInteractiveShare.exe" (
    for %%F in ("dist\pc\OpenInteractiveShare.exe") do echo [ OK ] PC EXE: %%~fF  ^(%%~zF bytes^)
) else (
    echo [FAIL] dist\pc\OpenInteractiveShare.exe is missing.
    popd
    exit /b 1
)

set "FOUND_ANDROID=0"
if exist "dist\android\OpenInteractiveShare-monitor-release.apk" (
    for %%F in ("dist\android\OpenInteractiveShare-monitor-release.apk") do echo [ OK ] APK: %%~fF  ^(%%~zF bytes^)
    set "FOUND_ANDROID=1"
)
if exist "dist\android\OpenInteractiveShare-monitor-release-unsigned.apk" (
    for %%F in ("dist\android\OpenInteractiveShare-monitor-release-unsigned.apk") do echo [WARN] Unsigned APK: %%~fF  ^(%%~zF bytes^)
    set "FOUND_ANDROID=1"
)
if exist "dist\android\OpenInteractiveShare-monitor-debug.apk" (
    for %%F in ("dist\android\OpenInteractiveShare-monitor-debug.apk") do echo [INFO] Debug APK: %%~fF  ^(%%~zF bytes^)
    set "FOUND_ANDROID=1"
)
if "%FOUND_ANDROID%"=="0" (
    echo [FAIL] No APK was found in dist\android.
    popd
    exit /b 1
)

echo.
echo Build completed. Unsigned APK cannot be installed until it is signed.
popd
exit /b 0
