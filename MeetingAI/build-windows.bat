@echo off
setlocal
echo === Running Core Unit Tests ===
dotnet test tests\MeetingAI.Core.Tests\MeetingAI.Core.Tests.csproj -c Release
if %errorlevel% neq 0 exit /b %errorlevel%

echo === Publishing Standalone Windows 10/11 (win-x64) MeetingAI.exe ===
if exist dist\win-x64 rmdir /s /q dist\win-x64
dotnet publish src\MeetingAI.App\MeetingAI.App.csproj ^
  -c Release ^
  -r win-x64 ^
  --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:IncludeAllContentForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true ^
  -p:AllowedReferenceRelatedFileExtensions=none ^
  -p:DebugType=none ^
  -o dist\win-x64

if %errorlevel% neq 0 exit /b %errorlevel%
echo.
echo Hoan tat! File chay nam tai: dist\win-x64\MeetingAI.exe
pause
