@echo off
rem ============================================================
rem  开机助手 - 登录启动 (Login).bat
rem  本文件由“开机助手”自动生成，请勿手动修改。
rem  @assistant:generated
rem  生成时间: 2026-09-11 14:06:01
rem  关联脚本: 0 个
rem ============================================================

rem 首次运行时用 mshta 以隐藏窗口重新启动自身，避免弹出命令行黑框。
if "%~1"=="__assistant_hidden__" goto __assistant_run
mshta vbscript:createobject("wscript.shell").run("cmd /c ""%~f0"" __assistant_hidden__",0)(window.close)
exit /b

:__assistant_run
setlocal
cd /d "%~dp0"


endlocal
exit /b
