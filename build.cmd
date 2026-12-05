@echo off
rem Builds LarpLauncher.exe into publish\. Needs the .NET 8 SDK.
cd /d "%~dp0"
dotnet publish src\LarpLauncher.csproj -c Release -o "%~dp0publish" -nologo || goto :fail
echo Built: %~dp0publish\LarpLauncher.exe
exit /b 0
:fail
echo Build failed.
exit /b 1
