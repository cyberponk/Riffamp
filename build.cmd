@echo off
rem build.cmd     -> publish\fd  (Newamp.exe starter + Newamp.App.exe player; the starter gets .NET 10 when missing)
rem build.cmd sc  -> publish\sc  (one self-contained Newamp.exe, no .NET needed)
setlocal
set DOTNET=Y:\tools\DOTNET-10-SDK\dotnet.exe
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1
cd /d "%~dp0"
if /i "%1"=="sc" (
  "%DOTNET%" publish src\Newamp -c Release -r win-x64 --self-contained -p:AssemblyName=Newamp -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\sc || exit /b 1
  goto :eof
)
if exist publish\fd rmdir /s /q publish\fd
"%DOTNET%" publish src\Newamp -c Release -o publish\fd || exit /b 1
"%DOTNET%" publish src\Launcher -c Release -o publish\fd || exit /b 1
rem this computer already has .NET 10 with the SDK: the starter uses it instead of downloading a copy
> publish\fd\dotnet.path echo Y:\tools\DOTNET-10-SDK
