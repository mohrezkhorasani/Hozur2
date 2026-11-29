@echo off
chcp 65001 >nul
setlocal enabledelayedexpansion

echo ========================================
echo   Hozur2 - Commit ^& Push Both Repos
echo ========================================
echo.

set /p COMMIT_MSG="Enter commit message (leave empty for default): "
if "%COMMIT_MSG%"=="" set COMMIT_MSG=chore: update changes

echo.
echo [1/2] Backend: F:\DOTNET\New folder (CoreMe2)
echo ----------------------------------------
cd /d "F:\DOTNET\New folder"
git status -s
git add -A
git diff --cached --quiet
if errorlevel 1 (
    git commit -m "%COMMIT_MSG%"
    if errorlevel 1 (
        echo [ERROR] Backend commit failed!
        pause
        exit /b 1
    )
) else (
    echo No new changes to commit in Backend.
)
git push origin CoreMe2
if errorlevel 1 (
    echo [ERROR] Backend push failed!
    pause
    exit /b 1
)

echo.
echo [2/2] Frontend: F:\jsb\pesteh\bbb (react-app)
echo ----------------------------------------
cd /d "F:\jsb\pesteh\bbb"
git status -s
git add -A
git diff --cached --quiet
if errorlevel 1 (
    git commit -m "%COMMIT_MSG%"
    if errorlevel 1 (
        echo [ERROR] Frontend commit failed!
        pause
        exit /b 1
    )
) else (
    echo No new changes to commit in Frontend.
)
git push origin react-app
if errorlevel 1 (
    echo [ERROR] Frontend push failed!
    pause
    exit /b 1
)

echo.
echo ========================================
echo   Done! Both repositories pushed.
echo ========================================
pause
