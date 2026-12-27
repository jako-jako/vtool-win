@echo off
rem SPDX-License-Identifier: Apache-2.0
rem Builds dist\vtool.exe for .NET Framework 4.8 and runs the unit tests.
rem Needs the .NET 10 SDK (only its C# compiler is used). No NuGet packages.
setlocal
pushd "%~dp0" || exit /b 1
set "SDK="
for /f "tokens=1*" %%a in ('dotnet --list-sdks') do (
  set "SDK=%%a"
  set "ROOT=%%b"
)
if not defined SDK (
  echo .NET 10 SDK not found.
  goto fail
)
set "CSC=%ROOT:~1,-1%\%SDK%\Roslyn\bincore\csc.dll"
set "REFS=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319,%WINDIR%\System32\WinMetadata"
if not exist dist mkdir dist
if not exist obj mkdir obj
dotnet "%CSC%" -nologo -noconfig -lib:"%REFS%" @build.rsp -target:exe -out:dist\vtool.exe -win32manifest:app.manifest *.cs compat\*.cs || goto fail
dotnet "%CSC%" -nologo -noconfig -lib:"%REFS%" @build.rsp -target:exe -out:obj\tests.exe Core.cs Args.cs CommandLine.cs tests\Tests.cs compat\Compat.cs compat\IndexRange.cs || goto fail
obj\tests.exe || goto fail
echo Built: %~dp0dist\vtool.exe
popd
exit /b 0
:fail
popd
exit /b 1
