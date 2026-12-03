@echo off
chcp 65001 >nul
setlocal EnableExtensions

title LearnNN - Local Host (Port 5186)

set "APP_PORT=5186"
set "APP_URL=http://localhost:%APP_PORT%"
set "PROJECT_DIR=%~dp0Source"
set "PROJECT_PATH=%PROJECT_DIR%\LearnNN_WebBlazor.csproj"

echo ==================================================================
echo    [LOCAL] LearnNN - KHOI DONG HOST LOCAL (KHONG DUNG TUNNEL)
echo ==================================================================
echo.

:: 1. Kiem tra .NET SDK
where dotnet >nul 2>&1
if errorlevel 1 (
    echo [LOI] Khong tim thay 'dotnet' CLI. Vui long cai dat .NET 10 SDK.
    pause
    exit /b 1
)

:: 2. Kiem tra file du an
if not exist "%PROJECT_PATH%" (
    echo [LOI] Khong tim thay file du an: %PROJECT_PATH%
    pause
    exit /b 1
)

:: 3. Dung tien trinh LearnNN cu dang chay tren cong 5186 (hoac dang khoa file exe) de build lai ban moi
powershell -NoProfile -Command "$portPids = @(Get-NetTCPConnection -LocalPort %APP_PORT% -State Listen -ErrorAction SilentlyContinue | Select-Object -ExpandProperty OwningProcess -Unique); $appPids = @(Get-Process -Name 'LearnNN_WebBlazor' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id); $allPids = @($portPids + $appPids | Where-Object { $_ } | Sort-Object -Unique); if ($allPids.Count -gt 0) { foreach ($procId in $allPids) { Stop-Process -Id $procId -Force -ErrorAction SilentlyContinue }; Start-Sleep -Seconds 1; exit 0 } else { exit 1 }"
if %errorlevel%==0 (
    echo [!] Da dung phien ban LearnNN cu dang chay tren cong %APP_PORT%.
    echo.
)

:: 4. Luon build lai du an truoc khi khoi dong
echo [*] Dang build lai du an LearnNN_WebBlazor...
dotnet build "%PROJECT_PATH%" --no-incremental
if errorlevel 1 (
    echo.
    echo [LOI] Build that bai. Vui long kiem tra lai loi o tren.
    pause
    exit /b 1
)
echo [+] Build thanh cong.
echo.

echo [*] Dang khoi dong LearnNN tai: %APP_URL%
echo [*] Database SQLite: %PROJECT_DIR%\LearnNN_VocabDB.db
echo [*] Trinh duyet se tu dong mo khi ung dung san sang...
echo [*] Nhan Ctrl + C trong cua so nay de dung server.
echo ------------------------------------------------------------------
echo.

:: 5. Cho cong 5186 san sang roi tu dong mo trinh duyet (chay ngam)
start "" /b powershell -NoProfile -Command "$i=0; while ($i -lt 60) { if (Get-NetTCPConnection -LocalPort %APP_PORT% -State Listen -ErrorAction SilentlyContinue) { Start-Process '%APP_URL%'; break }; Start-Sleep -Milliseconds 500; $i++ }"

:: 6. Chay ung dung .NET Blazor trong thu muc Source de dung dung file DB LearnNN_VocabDB.db
pushd "%PROJECT_DIR%"
dotnet run --no-build --project "%PROJECT_PATH%" --launch-profile http
popd

echo.
echo [*] Da dung LearnNN Local Host.
pause
