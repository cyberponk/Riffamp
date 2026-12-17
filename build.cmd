@echo off
rem build.cmd     -> publish\fd  (Riffamp.exe starter + Riffamp.App.exe player; the starter gets .NET 10 when missing)
rem build.cmd sc  -> publish\sc  (one self-contained Riffamp.exe, no .NET needed)
rem build.cmd dist  -> publish\Riffamp-<version>-Setup.exe (self-contained x64 + ARM64; installs the right one)
rem                    and publish\Riffamp-<version>-Portable-<platform>.zip (unzip and run; data stays in its folder)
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
if /i "%1"=="setup" goto :setup
if /i "%1"=="dist" goto :setup
if /i "%1"=="sc" (
  "%DOTNET%" publish src\Riffamp -c Release -r win-x64 --self-contained -p:AssemblyName=Riffamp -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\sc || exit /b 1
  goto :eof
)
if exist publish\fd rmdir /s /q publish\fd
"%DOTNET%" publish src\Riffamp -c Release -o publish\fd || exit /b 1
"%DOTNET%" publish src\Launcher -c Release -o publish\fd || exit /b 1
rem the SDK that built it has the runtime too: the starter on this computer uses it instead of downloading a copy
for %%f in ("%DOTNET%") do > publish\fd\dotnet.path echo %%~dpf
goto :eof

:setup
rem every platform the player runs on: x64 and ARM64 (x86 is left out: the decoders and yt-dlp are 64-bit only)
if exist publish\setup rmdir /s /q publish\setup
for %%r in (win-x64 win-arm64) do (
  "%DOTNET%" publish src\Riffamp -c Release -r %%r --self-contained -p:AssemblyName=Riffamp -o publish\setup\sc-%%r || exit /b 1
)
rem the uninstaller is the setup without a payload; then the setup with both builds and the uninstaller inside
"%DOTNET%" build src\Setup -c Release --no-incremental -o publish\setup\uninstall || exit /b 1
copy /y publish\setup\uninstall\Riffamp-Setup.exe publish\setup\Uninstall.exe >nul || exit /b 1
"%DOTNET%" build src\Setup -c Release --no-incremental -p:Payload="%CD%\publish\setup" -o publish\setup\installer || exit /b 1
for /f "tokens=3 delims=<>" %%v in ('findstr /c:"<Version>" src\Setup\Setup.csproj') do set VER=%%v
del /q publish\Riffamp-*-Setup.exe publish\Riffamp-*-Portable-*.zip 2>nul
copy /y publish\setup\installer\Riffamp-Setup.exe "publish\Riffamp-%VER%-Setup.exe" >nul || exit /b 1
rem portable: the same builds in a Riffamp folder with portable.txt, which keeps the data in Riffamp\Data
for %%r in (win-x64 win-arm64) do (
  xcopy /e /i /q /y publish\setup\sc-%%r publish\setup\portable-%%r\Riffamp >nul || exit /b 1
  copy /y tools\portable.txt publish\setup\portable-%%r\Riffamp\portable.txt >nul || exit /b 1
  "%SystemRoot%\System32\tar.exe" -a -c -f "publish\Riffamp-%VER%-Portable-%%r.zip" -C publish\setup\portable-%%r Riffamp || exit /b 1
)
dir /b publish\Riffamp-%VER%-*
