自用修改版，**非官方版本**。基于 [Jack251970/ContextMenuManager](https://github.com/Jack251970/ContextMenuManager) 4.0.0.9，原作者为 [蓝点lilac](https://github.com/BluePointLilac/ContextMenuManager)，以 GPL-3.0 协议开源。

## 下载哪个
- **ContextMenuManager.exe**（推荐）：自带运行时，双击即用
- **ContextMenuManager-needs-dotnet10.exe**：体积小，需要先安装 .NET 10 桌面运行时（x64）

适用于 64 位 Windows 10 / 11。程序没有数字签名，Windows 可能提示“未知发布者”，可用 `SHA256SUMS.txt` 核对文件。

## 与原版的区别
- 不再更改系统注册表项的所有者和权限
- 修复较新 Windows 11 上切换经典菜单失效的问题（尚未在 Windows 11 上实测）
- 自动发现商店应用（AppX/MSIX）的右键菜单，不再显示已卸载的应用
- 禁用菜单项时不再写死 `%SystemRoot%` 等环境变量
- 重启程序不再使用临时脚本，读取图标时不再执行 DLL 中的代码
- 默认字典内置在程序中，去掉了检查更新、捐赠页和字典页

## 已知问题
- “登录时自动恢复备份”在恢复“增强菜单”和“详细编辑”时可能静默失败，不建议开启
