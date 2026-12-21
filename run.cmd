@echo off
rem 本地启动脚本：只在本进程内指定 SDK/运行时位置，不修改系统 PATH 或 DOTNET_ROOT，
rem 不影响其他依赖旧版 .NET SDK/运行时的软件。
setlocal
set "DOTNET_ROOT=%USERPROFILE%\.dotnet"
set "PATH=%DOTNET_ROOT%;%PATH%"
"%DOTNET_ROOT%\dotnet.exe" run --project "%~dp0src\FluentMarkdown.App\FluentMarkdown.App.csproj" --property:Platform=x64 %*
