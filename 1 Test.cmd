@echo off
rem Runs the tests of everything except the PDF engine. Needs the .NET 10 SDK. Downloads nothing.
cd /d "%~dp0"
dotnet run --project src\Tests\Tests.csproj
echo.
pause
