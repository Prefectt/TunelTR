# Yeni surum hazirlar: surumu yazar, derler, imzalar.
#   .\yayinla.ps1 -Depo kullaniciadin/TunelTR -Surum 1.0.0
# Cikan TunelTR.exe ve TunelTR.exe.sig dosyalarini GitHub'da "v1.0.0" etiketli bir Release'e yukle.
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$')][string]$Depo,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Surum,
    [string]$AnahtarYolu = "$env:USERPROFILE\.tuneltr\imza-anahtari.xml"
)
$ErrorActionPreference = 'Stop'

function New-Rsa {
    $rsa = New-Object Security.Cryptography.RSACryptoServiceProvider(3072, (New-Object Security.Cryptography.CspParameters(24)))
    $rsa.PersistKeyInCsp = $false
    $rsa
}

$rsa = New-Rsa
if (Test-Path $AnahtarYolu) {
    $rsa.FromXmlString([IO.File]::ReadAllText($AnahtarYolu))
} else {
    New-Item -ItemType Directory -Force (Split-Path $AnahtarYolu) | Out-Null
    [IO.File]::WriteAllText($AnahtarYolu, $rsa.ToXmlString($true))
    Write-Host "YENI imza anahtari olusturuldu: $AnahtarYolu"
    Write-Host "Bu dosyayi YEDEKLE ve KIMSEYLE PAYLASMA. Kaybedersen eski kullanicilar guncelleme alamaz."
}
$acik = $rsa.ToXmlString($false)

$kaynak = @"
// Bu dosyayi yayinla.ps1 yeniden yazar. Guncelleme kaynagi bilerek programin icine gomulur.
using System.Reflection;

[assembly: AssemblyTitle("TunelTR")]
[assembly: AssemblyProduct("TunelTR")]
[assembly: AssemblyVersion("$Surum.0")]
[assembly: AssemblyFileVersion("$Surum.0")]

namespace TunelTR
{
    public static class Yayin
    {
        public const string Surum = "$Surum";
        public const string Depo = "$Depo";          // "kullanici/depo"
        public const string AcikAnahtar = "$acik";   // RSA acik anahtar (XML)
    }
}
"@
[IO.File]::WriteAllText("$PSScriptRoot\src\Yayin.cs", $kaynak)

& "$PSScriptRoot\derle.ps1"

$imza = $rsa.SignData([IO.File]::ReadAllBytes("$PSScriptRoot\TunelTR.exe"), [Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256'))
[IO.File]::WriteAllBytes("$PSScriptRoot\TunelTR.exe.sig", $imza)
"Imzalandi. GitHub Release (etiket v$Surum) icine TunelTR.exe ve TunelTR.exe.sig dosyalarini yukle."
