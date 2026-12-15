@echo off
rem Runs the tests, then builds Annexsure.exe into the "program" folder. Needs the .NET 10 SDK.
rem The program is built only if every test passes.
rem The FIRST build downloads PDFsharp, MigraDoc and the libraries they need from nuget.org. After that no internet is needed.
cd /d "%~dp0"
dotnet run --project src\Tests\Tests.csproj
if errorlevel 1 (
  echo.
  echo The tests did not all pass, so the program was not built. The lines above that begin with FAIL say which.
  pause
  exit /b 1
)
echo.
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
