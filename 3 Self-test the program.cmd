@echo off
rem Builds a bundle from invented documents with the real PDF engine and checks it.
cd /d "%~dp0"
if not exist "program\Annexsure.exe" (
  echo Run "2 Build program.cmd" first.
  pause
  exit /b 1
)
"program\Annexsure.exe" selftest
