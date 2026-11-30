$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$script = Join-Path $PSScriptRoot 'Windows11-Optimize.ps1'
$source = Join-Path $PSScriptRoot 'Optimizer.cs'
$output = Join-Path $PSScriptRoot 'WindowsOptimizer.exe'
& $compiler /nologo /target:winexe /optimize+ /platform:anycpu /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/resource:$script,Optimize.ps1" "/out:$output" $source
if ($LASTEXITCODE -ne 0) { throw "C# compiler exited with code $LASTEXITCODE" }
