@echo off
REM Build zDS5AudioRouter.asi (x64) from MSVC x64 Native Tools Command Prompt
cl /nologo /O2 /LD /W4 zDS5AudioRouter.c /link /OUT:zDS5AudioRouter.asi kernel32.lib user32.lib
if errorlevel 1 exit /b 1
del /q zDS5AudioRouter.obj zDS5AudioRouter.exp zDS5AudioRouter.lib 2>nul
echo Built zDS5AudioRouter.asi successfully.
