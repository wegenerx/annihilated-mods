@echo off
setlocal
python "%~dp0save_anywhere.py" install %*
set "result=%errorlevel%"
pause
exit /b %result%
