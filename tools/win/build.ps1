# Build OGD77Settings.exe with the .NET Framework 4 C# compiler (no Visual Studio needed).
$ErrorActionPreference = "Stop"
$src = Join-Path $PSScriptRoot "OGD77Settings.cs"
$out = Join-Path $PSScriptRoot "OGD77Settings.exe"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { $csc = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe" }
& $csc /nologo /target:winexe /codepage:65001 /utf8output "/out:$out" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.dll $src
if ($LASTEXITCODE -ne 0) { throw "csc failed: $LASTEXITCODE" }
Write-Output "built: $out"
