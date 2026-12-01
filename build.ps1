# 桌面管家 本地构建脚本
# 在 Windows 上运行：右键此文件 -> 使用 PowerShell 运行；或在项目根目录执行 .\build.ps1
# 说明：本脚本仅负责在 Windows 本机构建（WPF/WinForms 无法在 Linux/macOS 上编译）。

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Definition
Set-Location $root

# 1. 检查 .NET 10 SDK
function Ensure-DotNet {
    $sdk = (dotnet --version) 2>$null
    if ($LASTEXITCODE -eq 0 -and $sdk) {
        Write-Host "检测到 .NET SDK: $sdk"
        return
    }
    Write-Host "未检测到 .NET SDK。请先安装 .NET 10 SDK（https://dotnet.microsoft.com/download），再运行本脚本。" -ForegroundColor Yellow
    Write-Host "安装完成后，请重新打开 PowerShell 并再次执行 .\build.ps1"
    exit 1
}
Ensure-DotNet

# 2. 发布自包含 Windows 应用
$output = Join-Path $root 'artifacts\publish'
Write-Host "正在发布到 $output ..."
dotnet publish .\src\DesktopManager\DesktopManager.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $output
if ($LASTEXITCODE -ne 0) {
    Write-Host "发布失败，请查看上方错误信息。" -ForegroundColor Red
    exit 1
}

Write-Host ""
Write-Host "构建完成！程序位于：$output" -ForegroundColor Green
Write-Host "双击 $output\桌面管家.exe 即可运行。" -ForegroundColor Green

# 3. 在文件资源管理器中打开输出目录
Start-Process explorer.exe -ArgumentList (Split-Path -Parent $output)
