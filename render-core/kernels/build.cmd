@echo off
setlocal
set "vs="
set "finder=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%finder%" goto unavailable
for /f "usebackq delims=" %%i in (`"%finder%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vs=%%i"
if not defined vs goto unavailable
call "%vs%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
cl.exe /nologo /std:c11 /O2 /MT /W4 /WX /fp:precise /LD /guard:cf "%~dp0blur.c" "%~dp0tessellate.cpp" /Fe:Vector2D.Kernels.dll /link /NOIMPLIB /guard:cf
exit /b %errorlevel%

:unavailable
echo MSVC x64 not installed. Using managed kernels.
exit /b 0
