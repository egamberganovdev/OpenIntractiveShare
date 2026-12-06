@echo off
rem Build and publish the self-contained Windows x64 PC client.
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" >nul 2>nul
if errorlevel 1 (
    echo [FAIL] Cannot enter the project directory.
    exit /b 1
)

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [FAIL] dotnet was not found on PATH. Install the .NET 10 SDK.
    popd
    exit /b 1
)

if not exist "dist\pc" mkdir "dist\pc"
if errorlevel 1 (
    echo [FAIL] Cannot create dist\pc.
    popd
    exit /b 1
)

rem Remove the old executable first so a failed build can never look successful.
if exist "dist\pc\OpenInteractiveShare.exe" (
    del /q "dist\pc\OpenInteractiveShare.exe"
    if errorlevel 1 (
        echo [FAIL] Cannot remove the old EXE. Close the running application and retry.
        popd
        exit /b 1
    )
)

echo Building Windows PC client (Release, win-x64, self-contained)...
dotnet publish "src\pc-client\OpenInteractiveShare.Pc\OpenInteractiveShare.Pc.csproj" ^
    -c Release ^
    -r win-x64 ^
    --self-contained true ^
    -p:EnableWindowsTargeting=true ^
    -o "dist\pc" ^
    --nologo
if errorlevel 1 (
    echo.
    echo [FAIL] PC publish failed. See the errors above. No new EXE was produced.
    popd
    exit /b 1
)

if not exist "dist\pc\OpenInteractiveShare.exe" (
    echo [FAIL] Publish reported success, but dist\pc\OpenInteractiveShare.exe is missing.
    popd
    exit /b 1
)
if not exist "dist\pc\OpenInteractiveShare.dll" (
    echo [FAIL] dist\pc\OpenInteractiveShare.dll is missing. The publish output is incomplete.
    popd
    exit /b 1
)

echo.
echo [ OK ] PC client published.
for %%F in ("dist\pc\OpenInteractiveShare.exe") do echo        EXE: %%~fF  ^(%%~zF bytes^)
echo        DIR: %CD%\dist\pc
echo Note: this is a self-contained publish directory, not an installer.
echo Note: execution was not verified unless it was run on Windows.
popd
exit /b 0
