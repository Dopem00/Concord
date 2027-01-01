@echo off
rem Builds and runs OptionReaderTest.cpp with the VS 2022 Build Tools (no game, no CommonLib). Output: %TEMP%\ConcordCompanionTests
setlocal
set "HERE=%~dp0"
set "OUT=%TEMP%\ConcordCompanionTests"
if not exist "%OUT%" mkdir "%OUT%"
call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\Common7\Tools\VsDevCmd.bat" -arch=x64 -host_arch=x64 -no_logo
if errorlevel 1 exit /b %errorlevel%
cl /nologo /std:c++latest /W4 /WX /EHsc /permissive- /utf-8 /I "%HERE%..\src" /I "%HERE%..\include" "%HERE%OptionReaderTest.cpp" /Fo"%OUT%\\" /Fe"%OUT%\OptionReaderTest.exe"
if errorlevel 1 exit /b %errorlevel%
"%OUT%\OptionReaderTest.exe"
