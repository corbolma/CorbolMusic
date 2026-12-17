@echo off
rem Compila CorbolMusic.exe con il compilatore C# incluso in Windows (.NET Framework 4.x)
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo Compilatore csc.exe non trovato.
  exit /b 1
)
cd /d "%~dp0"
rem System.Speech (voci di Windows) sta nella sottocartella WPF del compilatore
for %%I in ("%CSC%") do set FW=%%~dpI
rem "build.bat cli" crea CorbolMusic-cli.exe (console) per i comandi /check /render /midi /ask
set TARGET=winexe
set OUT=CorbolMusic.exe
if /i "%1"=="cli" (set TARGET=exe& set OUT=CorbolMusic-cli.exe)
rem Icona dell'exe (e quindi della finestra): la genera make-icon.ps1 se manca
set ICON=
if not exist corbolmusic.ico powershell -NoProfile -ExecutionPolicy Bypass -File make-icon.ps1
if exist corbolmusic.ico set ICON=/win32icon:corbolmusic.ico /resource:corbolmusic.ico,CorbolMusic.corbolmusic.ico
"%CSC%" /nologo /codepage:65001 /target:%TARGET% /optimize+ /out:%OUT% %ICON% ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll ^
  /r:System.Web.Extensions.dll /r:System.Security.dll /r:System.Xml.dll /r:System.Xml.Linq.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:"%FW%WPF\System.Speech.dll" ^
  CorbolMusic.cs Abc.cs Score.cs Midi.cs Perform.cs Canto.cs Audio.cs Synth.cs SoundFont.cs Live.cs LiveUi.cs Mic.cs Mixer.cs Lesson.cs PianoMic.cs Fingering.cs Export.cs Tabs.cs Ai.cs Edit.cs Bars.cs Sections.cs ScoreUi.cs Lang.cs Version.cs CorbolLink.cs CorbolAi.cs CorbolAiForm.cs AiHost.cs Import.cs Track.cs AudioEdit.cs AudioAi.cs Updater.cs
if errorlevel 1 (
  echo Compilazione fallita.
  exit /b 1
)
echo Creato %OUT%
