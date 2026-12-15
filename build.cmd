@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ /out:qapAwake.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll qapAwake.cs
if errorlevel 1 exit /b 1
