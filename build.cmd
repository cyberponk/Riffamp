@echo off
rem build.cmd     -> publish\fd  (framework-dependent, needs the .NET 10 Desktop Runtime)
rem build.cmd sc  -> publish\sc  (one self-contained Rinamp.exe)
setlocal
set DOTNET=Y:\tools\DOTNET-10-SDK\dotnet.exe
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1
cd /d "%~dp0"
if /i "%1"=="sc" (
  "%DOTNET%" publish src\Rinamp -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\sc
) else (
  "%DOTNET%" publish src\Rinamp -c Release -o publish\fd
)
