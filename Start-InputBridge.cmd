@echo off
setlocal
pushd "%~dp0" || exit /b 1

set "inputBridgeExe="
if exist "dist\win-x64\InputBridge.exe" set "inputBridgeExe=dist\win-x64\InputBridge.exe"
if exist "dist\InputBridge-windows-x64.exe" set "inputBridgeExe=dist\InputBridge-windows-x64.exe"
if exist "dist\win-x64-single\InputBridge.exe" set "inputBridgeExe=dist\win-x64-single\InputBridge.exe"
if exist "InputBridge.exe" set "inputBridgeExe=InputBridge.exe"

if defined inputBridgeExe goto run_exe
if exist "InputBridge.dll" goto run_dll
echo InputBridge files are missing from this folder.
echo Extract the entire Windows ZIP before running this launcher, or run InputBridge-windows-x64.exe directly.
set "inputBridgeExit=1"
goto finish

:run_exe
".\%inputBridgeExe%" %*
set "inputBridgeExit=%errorlevel%"
goto finish

:run_dll
dotnet "%~dp0InputBridge.dll" %*
set "inputBridgeExit=%errorlevel%"

:finish
popd
if not "%inputBridgeExit%"=="0" if "%~1"=="" pause
exit /b %inputBridgeExit%
