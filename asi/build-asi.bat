@echo off
REM Build zDS5AudioRouter.asi (x64) from MSVC x64 Native Tools Command Prompt
cl /nologo /O2 /LD /W4 /utf-8 /D_CRT_SECURE_NO_WARNINGS zDS5AudioRouter.c /link /OUT:zDS5AudioRouter.asi kernel32.lib user32.lib ole32.lib
if errorlevel 1 exit /b 1
del /q zDS5AudioRouter.obj zDS5AudioRouter.exp zDS5AudioRouter.lib 2>nul
echo Built zDS5AudioRouter.asi successfully.
