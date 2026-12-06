@echo off
rem Launch the PC client. Uses the published EXE when present, otherwise dotnet run.
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0" >nul 2>nul
if errorlevel 1 (
    echo [FAIL] Cannot enter the project directory.
    exit /b 1
)

if not exist "dist\pc\OpenInteractiveShare.exe" goto :run_from_source

call :run_published
set "APP_EXIT=%ERRORLEVEL%"
popd
exit /b %APP_EXIT%

:run_from_source
where dotnet >nul 2>nul
if errorlevel 1 (
    echo [FAIL] No published EXE found and dotnet is not on PATH.
    echo        Run build_pc.bat first, or install the .NET 10 SDK.
    popd
    exit /b 1
)

echo Published EXE not found. Running from source in Debug mode...
dotnet run --project "src\pc-client\OpenInteractiveShare.Pc\OpenInteractiveShare.Pc.csproj" -c Debug
if errorlevel 1 (
    echo [FAIL] dotnet run failed. See the errors above.
    popd
    exit /b 1
)

popd
exit /b 0

:run_published
echo Starting published PC client: %CD%\dist\pc\OpenInteractiveShare.exe
pushd "dist\pc"
"OpenInteractiveShare.exe"
set "APP_EXIT=%ERRORLEVEL%"
popd
if not "%APP_EXIT%"=="0" (
    echo [FAIL] PC client exited with code %APP_EXIT%.
    echo        Check that this is a Windows 10/11 x64 machine and inspect the publish output.
)
exit /b %APP_EXIT%
