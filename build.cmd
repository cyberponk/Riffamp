@echo off
rem build.cmd     -> publish\fd  (Riffamp.exe starter + Riffamp.App.exe player; the starter gets .NET 10 when missing)
rem build.cmd sc  -> publish\sc  (one self-contained Riffamp.exe, no .NET needed)
setlocal
rem this computer's own settings (git-ignored), e.g. set DOTNET_ROOT=D:\sdk\dotnet
if exist "%~dp0local.cmd" call "%~dp0local.cmd"
rem the .NET 10 SDK: DOTNET_ROOT, else dotnet on the PATH, else the default install folder
set DOTNET=
if defined DOTNET_ROOT if exist "%DOTNET_ROOT%\dotnet.exe" set "DOTNET=%DOTNET_ROOT%\dotnet.exe"
if not defined DOTNET for /f "delims=" %%d in ('where dotnet 2^>nul') do if not defined DOTNET set "DOTNET=%%d"
if not defined DOTNET if exist "%ProgramFiles%\dotnet\dotnet.exe" set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
if not defined DOTNET (echo The .NET 10 SDK was not found: install it from https://dotnet.microsoft.com, or set DOTNET_ROOT in local.cmd & exit /b 1)
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1
pushd "%~dp0"
if /i "%1"=="sc" (
  "%DOTNET%" publish src\Riffamp -c Release -r win-x64 --self-contained -p:AssemblyName=Riffamp -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\sc || exit /b 1
  goto :eof
)
if exist publish\fd rmdir /s /q publish\fd
"%DOTNET%" publish src\Riffamp -c Release -o publish\fd || exit /b 1
"%DOTNET%" publish src\Launcher -c Release -o publish\fd || exit /b 1
rem the SDK that built it has the runtime too: the starter on this computer uses it instead of downloading a copy
for %%f in ("%DOTNET%") do > publish\fd\dotnet.path echo %%~dpf
