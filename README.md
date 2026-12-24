# DNFCLF 连发与 DPS 工具

这是按 `无名空岛工具箱 0.2.6` 的实现方式构建的独立 Windows 桌面程序，提供：

- 全局物理键连发：Raw Input、低级键盘钩子回退、高精度调度、Win32 `SendInput` 扫描码注入；`F11` 全局开关连发。
- 连发保护：只有 `DNFC` 位于前台时才会注入；普通点按由游戏接收一次，持续按住约 `200ms` 后才开始连发。切换到浏览器、桌面或游戏聊天输入时会停止注入并补发抬起。聊天输入只暂停注入而不关闭连发总开关；关闭聊天后，聊天前仍保持按下的键约 `200ms` 后自动恢复，聊天中才按下的键不会误触发。切到浏览器等非游戏窗口后返回必须重新按键。
- 实时 DPS：复用同款 `DnfcLiveDamage.exe` 只读内存后端，显示全队有效时间 DPS、累计伤害、个人排行和透明置顶悬浮窗。
- 默认启用：每次打开软件后连发默认开启，可在当前会话按 `F11` 关闭；关闭、配置变更、锁屏、休眠和退出时自动补发按键抬起。
- 托盘运行：主窗口关闭按钮提供退出或最小化到托盘两种选择，隐藏主窗口不会停止连发与 DPS。托盘图标仅在选择“最小化到小图标”后出现，恢复主界面后立即移除。
- 程序图标：使用项目根目录的 `DNCLF_IC.jpg` 生成 `assets\DNFCLF.ico`，嵌入 `DNFCLF.exe`，并显示在主窗口、任务栏及系统托盘；`warmer\DnfCacheWarmer.exe` 保持默认图标并独立存放。

## 使用

1. 运行 `C:\Users\XOS\Desktop\DNFC自制连发工具\DNFCLF.exe`。程序清单要求管理员权限，启动时 Windows 会显示 UAC 提示。
2. 打开“实时 DPS”页，程序先用 `warmer\DnfCacheWarmer.exe` 只读预扫描并校验当前 DNFC 的类型地址缓存，再启动发布目录中的 `backend\DnfcLiveDamage.exe`，随后每 350 ms 读取本机状态。
3. 启动后连发默认开启，可在“连发设置”页添加物理键、设置 1–1000 ms 间隔，或按 `F11` 临时关闭/重新开启。绑定键需要保持按住约 `200ms` 才开始连发，短按不会重复输入，切出游戏后也不会连发。
4. DPS 页右侧提供“关闭 DPS（F12）”/“开启 DPS（F12）”按钮。按 F12 可在开启与关闭之间切换：关闭时会停止采集并隐藏悬浮窗，再按一次 F12 或点击“开启 DPS（F12）”即可恢复。
5. 需要浮动排名时，在 DPS 页勾选“显示悬浮窗”；拖动悬浮窗可调整位置。
6. 点击主窗口关闭按钮会弹出选择框：选择“1. 退出软件”会释放连发、DPS 后端并退出；选择“2. 最小化到小图标”会隐藏主窗口到系统托盘，连发和 DPS 继续运行。双击托盘图标或右键选择“显示主界面”可恢复；托盘右键“退出软件”可直接退出。

配置和 DPS 类型缓存保存在 `%LOCALAPPDATA%\DNFCLF`：

- `settings.json`：键位、间隔、悬浮窗偏好。`Enabled` 会在每次打开软件时强制恢复为 `true`；当前会话中仍可按 `F11` 临时关闭。
- 连发开关快捷键为 `F11`，DPS 关闭快捷键为 `F12`；两者都会自动从连发绑定中排除，避免抢占同一个物理键。
- `backend-types.json`：只读后端扫描到的 IL2CPP 类型缓存，绑定游戏 PID 和启动时间后复用。

如需便携或测试目录，可在启动前设置环境变量 `DNFCLF_DATA_DIR`，上述两个文件会改存到该目录。

## 目录

源码项目根目录为 `C:\Users\XOS\Desktop\DNFCLF`，构建产物默认发布到 `C:\Users\XOS\Desktop\DNFC自制连发工具`。项目级约束和长期记忆保存在根目录的 `AGENTS.md`。

```text
src/
  Program.cs              单实例入口
  MainForm.cs             主界面、DPS 轮询和配置交互
  RepeaterEngine.cs       连发状态机、调度线程、安全释放
  NativeInput.cs          Raw Input、WH_KEYBOARD_LL、SendInput
  KeyCatalog.cs           物理键到 VK/扫描码映射
  DpsBackendClient.cs     本机 HTTP 客户端和后端进程管理
  OverlayForm.cs          置顶透明 DPS 悬浮窗
  KeyCaptureForm.cs       物理键录入窗口
  AppSettings.cs          配置校验和原子保存
  DnfCacheWarmer.cs       并行只读类型预扫描与缓存生成助手
backend/
  DnfcLiveDamage.exe      与工具箱 0.2.6 同款的只读 DPS 后端模板
app.manifest              requireAdministrator、Per-Monitor DPI、Common Controls 6
build.ps1                 .NET Framework 4.8 csc 构建脚本
AGENTS.md                 项目约束、运行路径和当前实现记忆
```

## 构建

本机不需要安装 .NET SDK；Windows 自带的 .NET Framework 4.8 x64 编译器即可构建：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

默认输出为：

- `C:\Users\XOS\Desktop\DNFC自制连发工具\DNFCLF.exe`
- `C:\Users\XOS\Desktop\DNFC自制连发工具\warmer\DnfCacheWarmer.exe`
- `C:\Users\XOS\Desktop\DNFC自制连发工具\backend\DnfcLiveDamage.exe`

如需临时发布到其他目录，可传入参数：`.\build.ps1 -OutputDir '目标目录'`。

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

`DnfcLiveDamage.exe` 由管理员主程序作为子进程启动，环境变量 `WUMING_BACKEND_CACHE` 指向本程序数据目录。它读取 `DNFC` 游戏进程中的 IL2CPP 战斗统计对象，本身只调用 `VirtualQueryEx` 和 `ReadProcessMemory`，不写游戏内存。

为遵守游戏规则，输出副本在构建时会禁用原后端的 `ReadRoomState`：该方法在访问游戏内存前直接返回，因此不会读取或枚举当前房间的怪物列表。界面中的“怪物数量”固定显示“已屏蔽”，客户端会丢弃后端可能返回的 `monsterCount`、`hasMonsters` 和 `roomStateKnown`。战斗计时不再因房间怪物列表而暂停，但仍使用只读战斗伤害数据计算 DPS。

原后端首次启动会针对每个类名重复进行全内存扫描，在 6 GB 以上的游戏进程上可能需要数分钟。`DnfCacheWarmer.exe` 使用相同的只读权限和原后端校验函数：

- 一次扫描匹配全部类名，优先检查实际所在的低地址区；缺少核心项时才回退扫描其余私有内存。
- 按内存顺序收集类引用并调用原 `LooksLikeNamedClass` 校验，再分段并行查找和校验对象实例。
- 通过原 `TrySaveTypeCache` 写出与后端完全兼容、绑定 DNFC PID 和进程启动时间的 `backend-types.json`。
- 同一游戏进程再次启动时直接命中缓存（实测约 0.1 秒）；新游戏进程首次定位实测约 7 秒。

界面会同步显示预扫描阶段；未运行 DNFC 时显示“等待游戏启动”，不再一直伪装为“正在连接”。程序调用：

- `GET /api/state`：读取 `totalDamage`、`trackedDamage`、`elapsedSec`、`dps` 及 `players[]`；房间怪物字段会在客户端被屏蔽。
- `POST /api/reset`：把当前累计伤害设为新基线，清零有效时间和追踪伤害。
- `POST /api/shutdown`：程序退出时只关闭由本程序启动的后端。

界面大号 DPS 使用后端给出的全队 `dps`；个人排行直接使用各玩家 `totalDamage`。悬浮窗按玩家累计伤害排序显示前四名。悬浮窗初始位置读取 `DNFC` 客户区的左上角和分辨率，以客户区左上角为原点，水平偏移为宽度的 `0.3%`、纵向偏移为高度的 `20%`；游戏分辨率或窗口位置变化后自动重新锚定，手动拖动后则保留用户位置。该功能针对工具箱 0.2.6 对应的游戏数据结构；游戏更新导致 IL2CPP 类型或偏移变化时，需要同步更新 `DnfcLiveDamage.exe`。

城镇与大厅中，后端状态为 `waiting`、计时为 `idle` 且没有战斗伤害时，DPS 界面与悬浮窗会自动关闭；进入副本并出现 `live`/`active`、运行中计时或有效伤害后，悬浮窗自动恢复。状态探测只使用上述战斗状态字段，不读取房间怪物列表。后端保持轻量运行以检测进入副本，手动按 F12 仍可停用整个自动监控。

关闭 DPS 后，界面会停止 350 ms 状态轮询、隐藏悬浮窗，并向本机 DPS 后端发送关闭请求；若缓存预热助手仍在运行也会一并终止。重新开启时先清理旧的停止状态，再自动执行缓存校验并重新连接只读后端。该开关只影响 DPS 采集，不会关闭 DNFC 游戏进程或连发功能。

## 开源协议与免责声明

本项目按 [MIT License](LICENSE) 开源。

- 本项目（团团DNFC工具箱）仅用于学习交流与个人辅助统计，严禁用于任何违法违规或商业用途。
- 本项目仅进行只读内存读取（`VirtualQueryEx`、`ReadProcessMemory`）与标准系统输入转发，不提供任何修改游戏内存、修改游戏数据、封包篡改、代码注入、自动化挂机或绕过反作弊的功能。
- 本项目与游戏开发商、发行商及运营商无任何关联；游戏名称、角色名、图标及相关素材的版权与商标均归各自权利人所有。
- 使用第三方辅助工具可能违反目标游戏的用户协议并导致账号处罚，风险由使用者自行承担。如权利方认为本项目存在不当之处，请通过 GitHub Issue 联系，我们将在核实后及时处理。
- 本软件按“原样（AS IS）”提供，开发者不对因使用或无法使用本软件所产生的任何直接或间接损失负责。
