[← 返回表情快发](../README.md)

# 构建与测试

表情快发是一个面向 Windows x64 的 WPF 应用。只想运行程序，可以直接[下载完整版](https://github.com/1813644081/emoji-hub-for-qq/releases/latest)。

## 准备环境

安装带 Windows 桌面组件的 **.NET 10 SDK**。程序使用 SDK 提供的桌面程序集，`NuGet.Config` 默认关闭外部包源。仓库中已有构建需要的词典和图标，无需另外准备 QQ 账号或个人表情库。

## 编译与发布

在包含 `Kiku.csproj` 的仓库根目录打开 PowerShell。

```powershell
dotnet build .\Kiku.csproj `
  -c Release

dotnet publish .\Kiku.csproj `
  -c Release `
  -p:PublishProfile=Portable
```

第一条命令编译程序。第二条使用 `Properties/PublishProfiles/Portable.pubxml` 生成 `dist\表情快发.exe`。该配置生成的单文件依赖目标电脑上的 .NET 10 桌面运行时 x64，表情库和偏好目录另存。

## 运行离线测试

在 Windows 桌面会话中，从仓库根目录运行以下脚本。

```powershell
.\test.ps1
```

脚本构建验证版本，在系统临时目录中创建独立的几何图案样本，并输出报告路径。测试使用模拟的粘贴目标，不写入系统剪贴板，也不会向 QQ 发消息。

检查范围包括系列选择与新建、改名和封面备份、关键词与搜索、目录扫描、收藏、GIF 帧与时长、拖放和粘贴、按系列去重、ZIP 导入导出与失败回滚。粘贴流程还会检查焦点恢复、剪贴板变化和取消操作。实际 QQ 客户端的表现仍需在对应版本中确认。

QQ 收藏测试在临时目录里模拟多个账号、原图和缩略图，检查增量导入、文件写入中断、自动导入和取消回滚。滚动测试会验证鼠标移动、窗口切换和快捷键松开的处理，并将滚轮消息发到测试程序自己的隐藏窗口。离线测试不需要登录 QQ。

快捷键测试会用两个隐藏窗口短暂注册空闲组合，验证冲突、重复录制同一组合、保存失败、启动回退和退出释放。录制界面测试使用模拟组合键，另需在运行版设置里实际按键验证。

设置窗口仅在用户点击录制后临时安装 Windows 键盘钩子，先核对前台窗口，再捕获单个组合键，避免录制时触发已注册的操作。录制成功、取消、窗口失去焦点或超时都会解除钩子。系统限制钩子时，仍可以录制传递给设置窗口的按键。保存时先用另一个 ID 注册新组合，偏好写入成功后才释放原来的快捷键。

## 更新词典和图标

只有修改这些资源时才需要 Python 或 Node.js。在仓库根目录运行对应命令。

- **东方角色词典**　编辑 `catalog-source.json`。在装有 `pypinyin==0.56.0` 的 Python 环境中运行 `python catalog.py`。
- **应用图标**　编辑 `icon.svg`。在装有 `@resvg/resvg-js` 的 Node.js 环境中运行 `node icon.cjs`。

[使用指南](guide.md) · [反馈问题](https://github.com/1813644081/emoji-hub-for-qq/issues)
