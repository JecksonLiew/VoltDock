# VoltDock · 无线外设电量桌面配件

一款基于 **.NET 9 WPF** 原生打造的 Windows 11 桌面磨砂小组件与任务栏胶囊电量监控工具，无需依赖任何第三方驱动或庞大后台套件，一站式查看耳机、鼠标、手柄、键盘等蓝牙与 2.4G 无线外设剩余电量。

## 核心特性

- **双形态自由切换**
  - **桌面磨砂小组件（Desktop Widget）**：采用 Windows 11 原生 DWM Acrylic 毛玻璃模糊 + 圆角边框，支持自由拖拽、边缘磁吸吸附、置顶切换、深色毛玻璃/清爽浅色一键切换，以及**精致卡片视图 / 极简紧凑视图**双排版。
  - **任务栏悬浮胶囊（Taskbar Pill）**：贴合任务栏右侧直接显示常用外设图标与实时电量百分比（支持底部渐变微进度条），点击即可展开/收起桌面小组件，全屏游戏/观影自动隐藏。
  - **系统托盘动态图标**：托盘实时绘制环形最低电量指示，悬停即可查看前 3 台在线设备电量。
- **多协议硬件电量引擎（零外部依赖）**
  - **Windows PnP / 蓝牙经典协议（HFP）与 Win11 原生电池属性**：覆盖 AirPods、Sony WH/WF、Bose、蓝牙鼠标/键盘/耳机及已配对的离线设备状态。
  - **BLE GATT 电池服务（`0x180F` / `0x2A19`）**：直接读取低功耗蓝牙外设精确电量。
  - **Logitech HID++ 2.0 协议**：支持 LIGHTSPEED / Bolt / Unifying 2.4G 接收器与有线直连（如 G PRO X 2 LIGHTSPEED、PRO X 2 DEX、Superlight 2、MX Master 等），支持 Unified Battery (`0x1004`)、Battery Status (`0x1000`) 与电压曲线估算 (`0x1001`)。
  - **Razer HyperSpeed HID 协议**：支持 90-byte Feature Report 读取 Viper V4 Pro / V3 Pro / V2 Pro、DeathAdder V3 Pro、Basilisk V3 Pro、BlackShark V2 Pro 等无线外设电量与充电状态。
  - **游戏手柄协议**：支持 Xbox 无线手柄（XInput 1.4）与 PlayStation DualSense / DualShock 4（USB & 蓝牙）。
- **实用体验**
  - **低电量悬浮弹窗提醒**：低于自定义阈值（默认 20%）自动从右下角平滑弹出提醒，带 30 分钟防打扰冷却。
  - **右键个性化管理**：支持设备重命名、固定/取消固定到任务栏胶囊、隐藏不需要的设备。
  - **内置硬件诊断日志 & 演示模式**：可在“偏好设置 -> 硬件诊断日志”查看每一条协议扫描结果，或一键开启演示模式预览 UI。

## 运行与编译

- **直接运行已编译版本**：双击 `bin\Release\net9.0-windows\VoltDock.exe`
- **创建桌面快捷方式**：右键以 PowerShell 运行 `CreateDesktopShortcut.ps1`
- **重新编译**：
  ```powershell
  dotnet build VoltDock.csproj -c Release
  ```
