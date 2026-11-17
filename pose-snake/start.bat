@echo off
chcp 65001 >nul
cd /d "%~dp0"

echo ============================================
echo   Pose Snake - 体感贪吃蛇
echo ============================================
echo.

REM 优先用 python，其次用 py 启动器
where python >nul 2>nul
if %errorlevel%==0 (
    python serve.py 8123
    goto :end
)

where py >nul 2>nul
if %errorlevel%==0 (
    py serve.py 8123
    goto :end
)

echo [错误] 没有找到 Python。
echo.
echo 请任选一种方式：
echo   1. 安装 Python: https://www.python.org/downloads/
echo      （安装时勾选 "Add Python to PATH"）
echo   2. 如果你装了 Node.js，在项目目录执行：
echo        npx --yes serve -l 8123 .
echo   3. 用 VS Code 的 "Live Server" 插件打开 index.html
echo.
pause

:end
