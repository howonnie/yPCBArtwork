@echo off
rem yPCBArtwork 게시 (명령줄). Visual Studio 게시가 실패할 때 이것으로 실행하면 실제 오류 메시지가 그대로 보입니다.
rem 결과: publish\yPCBArtwork.exe  (.NET 설치 없이 실행되는 단일 파일)
chcp 65001 >nul
cd /d "%~dp0"
taskkill /im yPCBArtwork.exe /f >nul 2>&1
dotnet publish src\yPCBArtwork.App\yPCBArtwork.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:PublishTrimmed=false -o publish
if errorlevel 1 (
  echo.
  echo *** 게시 실패: 위의 error 줄을 복사해서 알려 주세요 ***
  pause
  exit /b 1
)
echo.
echo 게시 완료: %~dp0publish\yPCBArtwork.exe
pause
