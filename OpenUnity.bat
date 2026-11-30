@echo off
rem Opens this project in the Unity editor with temporary files on D:\Temp instead of C: (which fills up),
rem so builds (Islands > Build Training Environment) and everything else the editor does write their temp files to D:.
rem Close the editor first if it is already open. Unity Hub still handles the licence as usual.
cd /d "%~dp0"
set "TEMP=D:\Temp"
set "TMP=D:\Temp"
if not exist "D:\Temp" mkdir "D:\Temp"
start "" "D:\Program Files\Unity\Hub\Editor\6000.6.4f1\Editor\Unity.exe" -projectPath "%~dp0."
