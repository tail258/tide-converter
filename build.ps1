param([string]$OutputDirectory = '')
$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$projectFile = Join-Path $projectRoot 'src\Tide\Tide.csproj'
$publishDir = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $projectRoot 'artifacts\Tide-win-x64' }
dotnet publish $projectFile -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -o $publishDir --nologo
if ($LASTEXITCODE -ne 0) { throw '发布失败。' }
foreach ($guide in @(@('USAGE.zh-CN.md', '使用说明.md'), @('USAGE.en.md', 'User-Guide.md'))) {
    $text = Get-Content -LiteralPath (Join-Path $projectRoot ('docs\' + $guide[0])) -Raw -Encoding utf8
    $text = $text.Replace('(../README.md)', '(https://github.com/tail258/tide-converter)').Replace('(../README.en.md)', '(https://github.com/tail258/tide-converter/blob/main/README.en.md)')
    $text = $text.Replace('(USAGE.en.md)', '(User-Guide.md)').Replace('(USAGE.zh-CN.md)', '(使用说明.md)').Replace('(VALIDATION.md)', '(https://github.com/tail258/tide-converter/blob/main/docs/VALIDATION.md)')
    Set-Content -LiteralPath (Join-Path $publishDir $guide[1]) -Value $text -Encoding utf8
}
Copy-Item -LiteralPath (Join-Path $projectRoot 'LICENSE') -Destination (Join-Path $publishDir 'LICENSE')
if(Test-Path -LiteralPath (Join-Path $projectRoot 'THIRD-PARTY-NOTICES.txt')) { Copy-Item -LiteralPath (Join-Path $projectRoot 'THIRD-PARTY-NOTICES.txt') -Destination $publishDir }
Write-Output "便携版已生成：$publishDir"
