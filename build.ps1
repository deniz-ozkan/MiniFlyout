# Builds MiniFlyout with the C# compiler that ships with Windows. Nothing else needs to be installed.
$ErrorActionPreference = 'Stop'
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$md  = "$env:WINDIR\System32\WinMetadata"
$gac = "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL"

function Find-Facade([string]$name) {
    (Get-ChildItem "$gac\$name" -Recurse -Filter "$name.dll" | Select-Object -First 1).FullName
}

$refs = @(
    "System.dll", "System.Drawing.dll", "System.Windows.Forms.dll", "System.Xaml.dll",
    "System.Net.Http.dll", "System.Web.Extensions.dll",
    "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll",
    "$fw\System.Runtime.WindowsRuntime.dll",
    (Find-Facade "System.Runtime"),
    (Find-Facade "System.Threading.Tasks"),
    (Find-Facade "System.Runtime.InteropServices.WindowsRuntime"),
    "$md\Windows.Foundation.winmd", "$md\Windows.Media.winmd", "$md\Windows.Storage.winmd"
) | Where-Object { $_ } | ForEach-Object { "/r:$_" }

Push-Location $PSScriptRoot
try {
    & "$fw\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /platform:anycpu /win32icon:MiniFlyout.ico /out:MiniFlyout.exe @refs MiniFlyout.cs
    if ($LASTEXITCODE -ne 0) { throw "Build failed" }
    "Built: $PSScriptRoot\MiniFlyout.exe"
} finally { Pop-Location }
