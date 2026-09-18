$ErrorActionPreference = 'Stop'
$projectFile = Join-Path $PSScriptRoot 'src\Tide\Tide.csproj'
dotnet build $projectFile --nologo
if ($LASTEXITCODE -ne 0) { throw '构建失败。' }
$appPath = Join-Path $PSScriptRoot 'src\Tide\bin\Debug\net8.0-windows10.0.19041.0\win-x64\Tide.exe'
$resultDir = Join-Path $PSScriptRoot ('work\self-test-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$process = Start-Process -FilePath $appPath -ArgumentList @('--self-test', ('"' + $resultDir + '"')) -WindowStyle Hidden -PassThru
Write-Output "自检正在运行，进程 ID：$($process.Id)"
Write-Output "结果目录：$resultDir"
Write-Output '完成后应出现 PASS.txt；若出现 FAIL.txt，请查看错误及 test-results.json。'
