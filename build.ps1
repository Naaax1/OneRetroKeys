$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$csc = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$source = Join-Path $root 'RetroKeys.cs'
$icon = Join-Path $root 'RetroKeys.ico'
$outdir = Join-Path $root 'dist'
New-Item -ItemType Directory -Path $outdir -Force | Out-Null
$exe = Join-Path $outdir 'RetroKeysOne.exe'
& $csc /nologo /target:winexe /platform:anycpu /optimize+ /win32icon:$icon /out:$exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:"$wpf\UIAutomationClient.dll" /reference:"$wpf\UIAutomationTypes.dll" /reference:"$wpf\WindowsBase.dll" $source
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
$p = Start-Process -FilePath $exe -ArgumentList '--selftest' -PassThru -Wait -WindowStyle Hidden
if ($p.ExitCode -ne 0) { throw "Self-test failed: $($p.ExitCode)" }
Write-Host "Built and checked $exe"