@echo off
rem build.cmd     -> publish\fd  (Rinamp.exe starter + Rinamp.App.exe player; the starter gets .NET 10 when missing)
rem build.cmd sc  -> publish\sc  (one self-contained Rinamp.exe, no .NET needed)
setlocal
set DOTNET=Y:\tools\DOTNET-10-SDK\dotnet.exe
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1
cd /d "%~dp0"
if /i "%1"=="sc" (
  "%DOTNET%" publish src\Rinamp -c Release -r win-x64 --self-contained -p:AssemblyName=Rinamp -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\sc || exit /b 1
  goto :eof
)
if exist publish\fd rmdir /s /q publish\fd
"%DOTNET%" publish src\Rinamp -c Release -o publish\fd || exit /b 1
"%DOTNET%" publish src\Launcher -c Release -o publish\fd || exit /b 1
rem this computer already has .NET 10 with the SDK: the starter uses it instead of downloading a copy
> publish\fd\dotnet.path echo Y:\tools\DOTNET-10-SDK
