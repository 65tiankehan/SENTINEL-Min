# 生成 src-tauri/payload/payload.zip —— 安装器内嵌的那份载荷。
#
# 用法：
#   pwsh -File scripts\build-payload.ps1
#   pwsh -File scripts\build-payload.ps1 -SptClientDir "E:\EFT" -SkipBuild
#
# 会先把插件与服务端各 build 一次（除非 -SkipBuild），再把产物拼成固定的目录结构：
#   BepInEx/plugins/SENTINEL.Min/{SENTINEL.Min.dll,SENTINEL.Min.pdb}
#   SPT_Runtime/user/mods/SENTINEL.Min.Server/{SENTINEL.Min.Server.dll,package.json}

[CmdletBinding()]
param(
    [string]$SptClientDir = "E:\EFT",
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$installer = Split-Path -Parent $here
$repo = Split-Path -Parent $installer
$stage = Join-Path $installer ".stage"
$payload = Join-Path $installer "src-tauri\payload\payload.zip"

if (-not $SkipBuild) {
    Write-Host "[1/4] 编译客户端插件"
    & dotnet build (Join-Path $repo "SENTINEL-Min.csproj") -c Release "-p:SptClientDir=$SptClientDir" --nologo | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "客户端构建失败" }

    Write-Host "[2/4] 编译服务端模组"
    & dotnet build (Join-Path $repo "Server\SENTINEL.Min.Server.csproj") -c Release --nologo | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "服务端构建失败" }
}

Write-Host "[3/4] 组装载荷目录"
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
$clientDir = Join-Path $stage "BepInEx\plugins\SENTINEL.Min"
$serverDir = Join-Path $stage "SPT_Runtime\user\mods\SENTINEL.Min.Server"
New-Item -ItemType Directory -Force -Path $clientDir, $serverDir | Out-Null

Copy-Item (Join-Path $repo "bin\Release\SENTINEL.Min.dll") $clientDir -Force
$pdb = Join-Path $repo "bin\Release\SENTINEL.Min.pdb"
if (Test-Path $pdb) { Copy-Item $pdb $clientDir -Force }

Copy-Item (Join-Path $repo "Server\bin\Release\net10.0\SENTINEL.Min.Server.dll") $serverDir -Force

# 版本只认 Shared\BuildInfo.cs 一个真相源：手写过 0.1.4，结果服务端 package.json 一直停在旧号
$buildInfo = Get-Content (Join-Path $repo "Shared\BuildInfo.cs") -Raw
$modVersion = [regex]::Match($buildInfo, 'Version\s*=\s*"([0-9.]+)"').Groups[1].Value
if (-not $modVersion) { throw "读不到 Shared\BuildInfo.cs 的 Version" }
Write-Host "载荷版本 = $modVersion"

$serverJson = @(
    '{'
    '  "name": "sentinel-min-server",'
    ('  "version": "' + $modVersion + '",')
    '  "author": "SENTINEL",'
    '  "license": "MIT",'
    '  "description": "SENTINEL MIN server-side: 保镖 profile 生成路由。"'
    '}'
) -join "`r`n"
Set-Content (Join-Path $serverDir "package.json") -Value $serverJson -Encoding UTF8

Write-Host "[4/4] 打包 payload.zip"
Remove-Item $payload -Force -ErrorAction SilentlyContinue
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $stage, $payload,
    [System.IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item $stage -Recurse -Force

$size = (Get-Item $payload).Length
Write-Host ("payload.zip = {0:N0} B" -f $size)
Write-Host "下一步：cd src-tauri; cargo build --release --offline"
