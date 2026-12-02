@echo off
setlocal
set "ROOT=%~dp0.."
set "WORK=%~dp0.work"
set "TEST_DLL=%~dp0bin\Release\net48\AutoCADFoundations.Tests.dll"
set "TEST_PATHS=%~dp0test-paths.local.txt"
set "ACADCORE=C:\Program Files\Autodesk\AutoCAD 2021\accoreconsole.exe"

if not exist "%TEST_PATHS%" (
    echo Local test paths not found: "%TEST_PATHS%"
    echo Copy Tests\test-paths.local.example.txt and configure the DWG paths first.
    exit /b 1
)

if not exist "%ACADCORE%" (
    echo AutoCAD 2021 Core Console not found: "%ACADCORE%"
    exit /b 1
)

if exist "%WORK%" rmdir /s /q "%WORK%"
if errorlevel 1 exit /b 1
mkdir "%WORK%"
if errorlevel 1 exit /b 1

dotnet build "%ROOT%\AutoCADFoundations.Plugin.csproj" --configuration Release
if errorlevel 1 exit /b 1

dotnet build "%~dp0AutoCADFoundations.Tests.csproj" --configuration Release
if errorlevel 1 exit /b 1

(
    echo _.SECURELOAD
    echo 0
    echo _.CMDECHO
    echo 1
    echo _.NETLOAD
    echo %TEST_DLL%
    echo KRFOUNDTESTS
) > "%WORK%\run.scr"

set "KRFOUND_TEST_WORK=%WORK%"
set "KRFOUND_TEST_PATHS=%TEST_PATHS%"
"%ACADCORE%" /s "%WORK%\run.scr" /l en-US
set "TEST_EXIT=%ERRORLEVEL%"

if exist "%WORK%\results.txt" type "%WORK%\results.txt"
if not "%TEST_EXIT%"=="0" goto :failed
if not exist "%WORK%\passed.flag" goto :failed

echo All regression tests passed.
rmdir /s /q "%WORK%"
exit /b 0

:failed
echo Regression tests failed. Diagnostic files: "%WORK%"
exit /b 1
