@echo off
rem Build KeyBlock.exe with the in-box .NET Framework compiler. No dependencies.
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /out:KeyBlock.exe /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll Program.cs
if %ERRORLEVEL%==0 echo Built KeyBlock.exe
pause
