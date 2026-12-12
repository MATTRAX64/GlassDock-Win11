@echo off
rem Recompile l'assistant des applications administrateur (voir AdminHelper.cs) vers Assets\GlassDockAdmin.exe
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize /out:"%~dp0..\Assets\GlassDockAdmin.exe" "%~dp0AdminHelper.cs"
