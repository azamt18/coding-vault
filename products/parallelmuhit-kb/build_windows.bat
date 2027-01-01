@echo off
rem builds parallelmuhit-kb.exe on windows. run from this folder after the pipeline has made extract\.
rem needs python 3.10+ and node.js (npm) on the path.
cd /d "%~dp0"

python -m pip install pyinstaller pyyaml pydantic beautifulsoup4 markdownify httpx || goto :fail
cd ui || goto :fail
call npm install || goto :fail
cd .. || goto :fail
python build.py || goto :fail

echo.
echo done. the program is in build\dist\parallelmuhit-kb.exe
pause
exit /b 0

:fail
echo.
echo build failed. read the messages above.
pause
exit /b 1
