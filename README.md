# 桌面管家 · Windows 桌面整理工具

[简体中文](README.md) · [English](docs/README.en.md) · [日本語](docs/README.ja.md) · [Español](docs/README.es.md)

桌面管家是一款免费开源的 Windows 桌面助手。把常用软件、项目文件和浏览器书签放进同一张桌面卡片，双击即可打开。卡片可以拖动、缩放和调节背景透明度，适合想按项目整理桌面图标、又希望继续使用 Windows 原生任务栏的人。

**[下载 Windows 安装包](https://github.com/zcqyktmh/desktop-manager/releases/latest/download/DesktopManager-Setup.exe)** · **[反馈问题或建议](https://github.com/zcqyktmh/desktop-manager/issues/new)** · **[在 GitHub 点 Star](https://github.com/zcqyktmh/desktop-manager/stargazers)** · [查看发布记录](https://github.com/zcqyktmh/desktop-manager/releases/latest)

安装包 `DesktopManager-Setup.exe` 面向 Windows x64，自带 .NET 运行时，默认安装到当前用户目录。

## 界面截图

![桌面管家设置，显示界面语言、桌面图标大小、卡片背景不透明度和壁纸选项](docs/screenshots/settings-zh-Hans.png)

[查看英文设置界面](docs/screenshots/settings-en.png)

## 三步整理工作桌面

1. 右键桌面空白处，选择「新建桌面分组」，例如「本周项目」。
2. 将桌面文件或应用快捷方式拖到卡片空白处，即可更改分组。**拖到文件夹图标上会实际移动文件**。
3. 点击卡片右上角「⋯」添加项目网址，或导入浏览器书签。用「显示方式」切换图标和列表，文件名较长时更方便查看。

## 常用功能

| 想做什么 | 在哪里操作 |
| --- | --- |
| 桌面图标分类 | 在桌面右键菜单选择「按文件类别自动分组」，将现有文件按文档、图片、应用程序等类别重新归组。 |
| 自定义桌面卡片 | 拖动标题移动卡片，拖动角点调整大小。在「设置 → 外观与壁纸」调整图标大小和卡片背景不透明度。 |
| 管理网址收藏 | 在「管理书签」中按 Ctrl+F 搜索名称、网址或文件夹。支持从 Chrome、Edge 等浏览器选择性导入，可单独设置哪些书签显示在桌面。 |
| 使用桌面小组件 | 在「设置 → 桌面小组件」开启待办清单、城市天气或系统状态。 |
| 更换壁纸 | 在「外观与壁纸」选择本地图片、浏览 Wikimedia Commons 壁纸库，或设置定时更换。 |
| 管理开机自启 | 从系统托盘打开设置，在「启动与数据」中开关登录启动或导出备份。 |

## 布局、备份与联网功能

布局、分组、书签和设置优先保存在程序目录的 `data/data.json`。该目录无法创建时，程序会尝试当前用户的 `%LOCALAPPDATA%\DesktopManager`。迁移前可在「启动与数据」中导出 JSON 备份。

桌面天气使用 Open-Meteo，在线壁纸来自 Wikimedia Commons。显示桌面书签时会联网获取网站图标，部分图标请求会使用 Google 的 favicon 服务。浏览器书签由用户从导入菜单主动选择。

## 多语言

- **安装向导**自动读取 Windows 显示语言，支持简体中文和 English。未匹配到支持的语言时使用英文。
- **应用设置**可在「设置 → 外观与壁纸 → 界面语言」选择「跟随 Windows」「简体中文」或「English」。选择会保存，重新打开设置窗口后生效。跟随 Windows 时，中文系统使用简体中文界面，其他语言使用英文。
- 应用内的双语范围目前为设置窗口。桌面卡片、托盘菜单及独立功能窗口目前以简体中文显示。

## 从源码构建

需要 Windows、.NET 10 SDK 和 Inno Setup 6.7.3 或更新版本。可以用官方 winget 包安装 Inno Setup：

```powershell
winget install --id JRSoftware.InnoSetup -e
dotnet publish .\src\DesktopManager\DesktopManager.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:DebugType=None -p:DebugSymbols=false `
  -o .\artifacts\publish
iscc .\installer\DesktopManager.iss
```

发布版本：推送 `v*` 格式的 Git 标签后，GitHub Actions 会构建 Windows 安装程序并附加到对应的 GitHub Release。也可以在 Actions 页面手动构建安装包。

## 反馈与支持

遇到问题时，可以附上桌面管家版本、Windows 版本和复现步骤。有功能想法也欢迎提交。 [提交反馈](https://github.com/zcqyktmh/desktop-manager/issues/new)

如果桌面管家帮你整理好了桌面，欢迎点个 Star，让更多需要桌面图标分类、文件分组和书签整理的用户找到它。 [在 GitHub 点 Star](https://github.com/zcqyktmh/desktop-manager/stargazers)

## 许可

源码按 [MIT License](LICENSE) 发布。
