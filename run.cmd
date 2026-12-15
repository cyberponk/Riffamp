@echo off
rem Starts Rinamp with the .NET runtime that came with the SDK in Y:\tools (no system-wide .NET 10 needed).
set DOTNET_ROOT=Y:\tools\DOTNET-10-SDK
start "" "%~dp0publish\fd\Rinamp.exe" %*
