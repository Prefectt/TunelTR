$ErrorActionPreference = 'Stop'
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$net\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 `
    "/out:$PSScriptRoot\TunelTR.exe" "/win32manifest:$PSScriptRoot\app.manifest" "/win32icon:$PSScriptRoot\app.ico" `
    "/resource:$PSScriptRoot\src\Ui.xaml,Ui.xaml" "/lib:$net,$net\WPF" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll `
    "$PSScriptRoot\src\Core.cs" "$PSScriptRoot\src\App.cs" "$PSScriptRoot\src\Ui.cs" "$PSScriptRoot\src\Motor.cs" "$PSScriptRoot\src\Guncelle.cs" "$PSScriptRoot\src\Yayin.cs"
if ($LASTEXITCODE -ne 0) { throw "Derleme basarisiz" }
"Hazir: $PSScriptRoot\TunelTR.exe"
