$ErrorActionPreference="Stop"
Set-Location (Join-Path $PSScriptRoot '..\..')
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /win32manifest:setup\bundle\app.manifest /win32icon:..\deliverables\Иконка-раскладка-ряд.ico /resource:bin\setup.zip,payload /out:..\deliverables\StickerLayout_Setup.exe setup\bundle\Setup.cs LocalizedDialog.cs
if($LASTEXITCODE){throw "Ошибка сборки"}
