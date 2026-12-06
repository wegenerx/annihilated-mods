@echo off
setlocal
python "%~dp0save_anywhere.py" restore %*
set "result=%errorlevel%"
pause
exit /b %result%
