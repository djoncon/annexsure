@echo off
rem Builds Annexsure.exe into the "program" folder. Needs the .NET 10 SDK.
rem The FIRST build downloads PDFsharp and the libraries it needs from nuget.org. After that no internet is needed.
cd /d "%~dp0"
dotnet publish src\App\App.csproj -c Release -o program
if errorlevel 1 (
  echo.
  echo The build did not finish. The lines above say why.
  pause
  exit /b 1
)
echo.
echo Built: %~dp0program\Annexsure.exe
echo Now run "3 Self-test the program.cmd".
pause
