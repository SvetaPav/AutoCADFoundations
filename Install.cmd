@echo off
setlocal
set "SOURCE=%~dp0bin\Release\net48\AutoCADFoundations.dll"
set "TARGET=%APPDATA%\Autodesk\ApplicationPlugins\AutoCADFoundations.bundle"

if not exist "%SOURCE%" (
    echo Release build not found: "%SOURCE%"
    echo Build the Release configuration first.
    pause
    exit /b 1
)

if not exist "%TARGET%\Contents" mkdir "%TARGET%\Contents"
if errorlevel 1 goto :error

copy /y "%~dp0AutoCADFoundations.bundle\PackageContents.xml" "%TARGET%\PackageContents.xml" >nul
if errorlevel 1 goto :error

copy /y "%SOURCE%" "%TARGET%\Contents\AutoCADFoundations.dll" >nul
if errorlevel 1 goto :error

echo.
echo Installation completed: "%TARGET%"
echo Restart AutoCAD. The KRFOUND command will then be available without NETLOAD.
echo.
pause
exit /b 0

:error
echo.
echo Installation failed. Close AutoCAD and run this file again.
echo.
pause
exit /b 1
