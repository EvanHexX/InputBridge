@echo off
if "%~1"=="" goto next_input
"%~dp0Start-InputBridge.cmd" --switch %*

:next_input
"%~dp0Start-InputBridge.cmd" --switch next
