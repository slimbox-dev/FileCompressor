# Windows built-in C# compiler; nothing to install.
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /codepage:65001 /optimize+ /platform:x64 /target:winexe "/win32icon:$PSScriptRoot\src\icon.ico" "/win32manifest:$PSScriptRoot\src\app.manifest" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$PSScriptRoot\파일 압축기.exe" "$PSScriptRoot\src\*.cs"
exit $LASTEXITCODE
