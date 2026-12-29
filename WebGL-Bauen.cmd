@echo off
setlocal
cd /d "%~dp0"
for /f "tokens=2" %%v in ('findstr /b "m_EditorVersion:" ProjectSettings\ProjectVersion.txt') do set "version=%%v"
set "editor=%ProgramFiles%\Unity\Hub\Editor\%version%\Editor\Unity.exe"
if not exist "%editor%" (
    echo Unity %version% fehlt unter "%editor%".
    pause
    exit /b 1
)
if not exist Logs mkdir Logs
echo Isles of Wealth wird fuer itch.io gebaut. Das kann einige Minuten dauern.
echo Bitte dieses Fenster bis zum Abschluss offen lassen.
start "" /wait "%editor%" -batchmode -nographics -quit -projectPath "%CD%" -buildTarget WebGL -executeMethod VoyageWebBuild.Release -logFile "%CD%\Logs\WebRelease.log"
if errorlevel 1 goto failed
if not exist "Builds\IslesOfWealth-WebGL.zip" goto failed
echo Fertig: "%CD%\Builds\IslesOfWealth-WebGL.zip"
pause
exit /b 0
:failed
echo Build fehlgeschlagen. Bitte Unity Hub anmelden und das Projekt im Editor schliessen.
echo Protokoll: "%CD%\Logs\WebRelease.log"
pause
exit /b 1
