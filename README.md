# 团团DNFC工具箱

独立 Windows 桌面程序（v1.0.1），提供按职业生效的物理键连发与只读内存 DPS 统计功能：

- 全局物理键连发：Raw Input、低级键盘钩子回退、高精度调度、Win32 `SendInput` 扫描码注入；支持自定义开启/关闭热键（含 `CTRL`/`ALT`/`SHIFT` 组合键，默认 `F11`）。
- 按职业生效：只读识别当前角色职业（支持当前开放的 6 个职业多选），可为同一物理键在不同职业下配置不同间隔。
- 连发保护：只有 `DNFC` 位于前台时才会注入；普通点按由游戏接收一次，持续按住约 `200ms` 后才开始连发。切换到浏览器、桌面或游戏聊天输入时会停止注入并补发抬起；关闭聊天后持续按住的键约 `200ms` 后自动恢复，切出非游戏窗口后返回必须重新按键。
- 实时 DPS：只读读取战斗统计数据，显示全队有效时间 DPS、累计伤害、个人排行和透明置顶悬浮窗；悬浮窗仅在游戏画面未被遮挡时显示（点桌面或外置聊天栏不会误隐藏）。
- 管理员启动检测：程序清单使用 `asInvoker`，未以管理员身份启动时会提示“请以管理员方式启动。”并退出。
- 托盘运行：主窗口关闭按钮提供退出或最小化到托盘两种选择，隐藏主窗口不会停止连发与 DPS。
- 内置关于与免责声明：右下角“关于 / 免责声明”可查看版本号、MIT 开源协议及免责声明。

## 使用

1. 将 Release 压缩包完整解压到本地目录，**右键 `DNFCLF.exe` → 以管理员身份运行**。
2. 打开“实时 DPS”页，程序会自动通过 `warmer\DnfCacheWarmer.exe` 预扫描并校验类型缓存，再启动 `backend\DnfcLiveDamage.exe`，每 350 ms 读取本机状态。
3. 启动后连发默认开启，可在“连发设置”页添加物理键、设置 `1–1000 ms` 间隔、勾选适用职业或自定义开启/关闭热键（支持组合键，5 秒无输入自动取消，冲突或不可绑定按键红底提示）。
4. DPS 页同样支持自定义开启/关闭热键（默认 `F12`）与“关闭 DPS”/“开启 DPS”按钮。
5. 需要浮动排名时，在 DPS 页勾选“显示悬浮窗”；拖动悬浮窗可调整位置。
6. 点击主窗口关闭按钮可选择退出软件或最小化到系统托盘（托盘后台运行不停止连发和 DPS）。

配置和 DPS 类型缓存保存在 `%LOCALAPPDATA%\DNFCLF`：

- `settings.json`：键位、间隔、悬浮窗偏好。`Enabled` 会在每次打开软件时强制恢复为 `true`；当前会话中仍可按 `F11` 临时关闭。
- 连发开关快捷键为 `F11`，DPS 关闭快捷键为 `F12`；两者都会自动从连发绑定中排除，避免抢占同一个物理键。
- `backend-types.json`：只读后端扫描到的 IL2CPP 类型缓存，绑定游戏 PID 和启动时间后复用。

如需便携或测试目录，可在启动前设置环境变量 `DNFCLF_DATA_DIR`，上述两个文件会改存到该目录。

## 目录

```text
src/
  Program.cs                 单实例入口与管理员权限检测
  MainForm.cs                主界面、DPS 轮询、热键录入和配置交互
  AboutDialog.cs             关于与免责声明弹窗
  JobCatalog.cs              开放职业目录与格式化
  CurrentJobReader.cs        只读角色职业监听器
  RepeaterEngine.cs          连发状态机、按职业过滤、调度线程与安全释放
  RepeaterForegroundGuard.cs 前台窗口与聊天输入检测
  NativeInput.cs             Raw Input、WH_KEYBOARD_LL、SendInput
  KeyCatalog.cs              物理键到 VK/扫描码映射
  DpsBackendClient.cs        本机 HTTP 客户端和后端进程管理
  OverlayForm.cs             置顶透明 DPS 悬浮窗
  KeyCaptureForm.cs          物理键录入窗口
  AppSettings.cs             配置校验和原子保存
  DnfCacheWarmer.cs          并行只读类型预扫描与缓存生成助手
backend/
  DnfcLiveDamage.exe         只读 DPS 采集后端
app.manifest                 asInvoker、Per-Monitor DPI、Common Controls 6
build.ps1                    .NET Framework 4.8 csc 构建脚本
```

## 构建

本机不需要安装 .NET SDK；Windows 自带的 .NET Framework 4.8 x64 编译器即可构建：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -OutputDir '.\dist'
```

构建后会在输出目录生成：

- `DNFCLF.exe`
- `warmer\DnfCacheWarmer.exe`
- `backend\DnfcLiveDamage.exe`

## 实现说明

### 连发

- 消息窗口通过 `RegisterRawInputDevices(RIDEV_INPUTSINK)` 接收全局物理键盘事件；Raw Input 注册失败时才安装 `WH_KEYBOARD_LL`。
- Raw Input 和钩子都会忽略 `dwExtraInfo == 0x574D4B50` 的自身注入事件。
- 后台线程使用 `Stopwatch` 和 `timeBeginPeriod(1)` 调度。物理键首次按下由游戏直接接收一次；持续按住约 `200ms` 后才由连发线程开始注入，短按或聊天打字不会产生重复字符。
- 连发前会校验当前前台窗口所属进程必须是 `DNFC`。切到浏览器、桌面或其他程序后立即释放所有连发按键并停止注入；`F11` 与 `F12` 全局开关仍可在任意窗口使用。
- 同时检查游戏窗口的输入法开启状态；检测到聊天文本输入时暂停连发并释放已注入按键，避免把字符键变成连续输入。游戏聊天期间保留聊天开始前已按下的物理键状态，但继续忽略聊天中产生的新按下；从聊天恢复游戏后重新计算 `200ms` 保持延迟，避免关闭聊天时立即误触发。
- 间隔不大于 1 ms 时，一次 `SendInput` 提交按下和抬起两个 `INPUT`；更大间隔时，按下后按 `min(3 ms, max(1 ms, 间隔/2))` 自动抬起。
- `SendInput` 设置 `KEYEVENTF_SCANCODE`，扩展键附加 `KEYEVENTF_EXTENDEDKEY`，抬起附加 `KEYEVENTF_KEYUP`。
- 低级钩子回退模式超过 3 秒收不到抬起时自动停止全部连发。输入未就绪时不会进入监听注入状态。

### DPS

- 仅使用只读接口（`VirtualQueryEx`、`ReadProcessMemory`）读取战斗统计数据，不写入游戏内存、不修改游戏数据。
- 构建副本已屏蔽房间怪物列表读取，客户端同时丢弃 `monsterCount`、`hasMonsters` 与 `roomStateKnown`。
- 通过 `warmer\DnfCacheWarmer.exe` 自动生成并复用类型缓存 `backend-types.json`（绑定当前游戏 PID 与启动时间）。
- 城镇自动待机隐藏悬浮窗，进入副本自动显示；悬浮窗默认锚定在 `DNFC` 客户区左上角 `(0.3%, 20%)`，仅在游戏画面未被遮挡时显示，拖动后保留自定义位置。
- 可随时通过自定义热键（默认 `F12`）或按钮开关 DPS 采集，不影响游戏进程或连发功能。

## 开源协议与免责声明

本项目按 [MIT License](LICENSE) 开源。

- 本项目（团团DNFC工具箱）仅用于学习交流与个人辅助统计，严禁用于任何违法违规或商业用途。
- 本项目仅进行只读内存读取（`VirtualQueryEx`、`ReadProcessMemory`）与标准系统输入转发，不提供任何修改游戏内存、修改游戏数据、封包篡改、代码注入、自动化挂机或绕过反作弊的功能。
- 本项目与游戏开发商、发行商及运营商无任何关联；游戏名称、角色名、图标及相关素材的版权与商标均归各自权利人所有。
- 使用第三方辅助工具可能违反目标游戏的用户协议并导致账号处罚，风险由使用者自行承担。如权利方认为本项目存在不当之处，请通过 GitHub Issue 联系，我们将在核实后及时处理。
- 本软件按“原样（AS IS）”提供，开发者不对因使用或无法使用本软件所产生的任何直接或间接损失负责。
