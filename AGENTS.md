# DNFCLF 项目记忆

## 项目与发布位置

- 源码项目根目录：`C:\Users\XOS\Desktop\DNFCLF`
- 默认发布目录：`C:\Users\XOS\Desktop\DNFC自制连发工具`
- 发布文件：`DNFCLF.exe`、`warmer\DnfCacheWarmer.exe`、`backend\DnfcLiveDamage.exe`
- 程序图标素材：`DNCLF_IC.jpg`；构建使用 `assets\DNFCLF.ico` 嵌入主程序和主窗口、任务栏及托盘。`warmer\DnfCacheWarmer.exe` 使用编译器默认图标。
- 运行时配置和类型缓存：`%LOCALAPPDATA%\DNFCLF\settings.json`、`backend-types.json`
- `build.ps1` 默认把可执行文件发布到上述发布目录；可用 `-OutputDir` 显式覆盖。

## 只读与游戏规则约束

- **仅允许只读内存读取**：读取游戏进程时只允许使用 `VirtualQueryEx`、`ReadProcessMemory` 等只读接口，进程打开权限仅限 `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION`。
- **严禁任何违规修改操作**：不得更改游戏进程、写入游戏进程内存、修改游戏数据、发送/伪造/篡改游戏封包、注入代码/DLL、Hook 游戏函数或调用会改变游戏状态的方法。
- **无法实现时必须告知触发规则**：若某项需求或功能因上述规则无法实现，必须直接拒绝并明确告知用户具体触发了哪一条规则及原因，不得静默跳过或尝试绕过。
- 不得恢复当前房间怪物列表读取或枚举。`ReadRoomState` 仅在发布副本构建时屏蔽，客户端同时丢弃 `roomStateKnown`、`hasMonsters`、`monsterCount`。
- 调试或迁移时不得关闭、重启或修改 `DNFC` 游戏进程；只可管理 `DNFCLF` 和其后端辅助进程。
- 不要提交、覆盖或替换项目原始 `backend\DnfcLiveDamage.exe` 的怪物屏蔽逻辑。

## 当前功能

- `F11`：全局开启/关闭连发；每次打开软件后连发默认开启，当前会话可随时关闭。
- 连发仅在 `DNFC` 前台且未处于游戏聊天输入状态时注入；短按不重复，切出后释放按键。
- 游戏聊天仅暂停注入，不会关闭连发总开关；关闭聊天后，聊天前持续按住的键约 200 ms 后自动恢复。聊天中才按下的键不会误触发，切到浏览器等非游戏窗口后返回必须重新按键。
- `F12`：开启/关闭 DPS。
- DPS 在城镇自动隐藏，检测到进入副本后自动显示；悬浮窗以 `DNFC` 客户区左上角为原点，按宽度 0.3%、高度 20% 定位。
- DPS 后端只读读取 IL2CPP 战斗统计对象。禁止修改游戏数据。
- 点击主窗口关闭按钮必须弹出两项选择：“1. 退出软件”或“2. 最小化到小图标”。最小化到托盘只隐藏主窗口，不停止连发和 DPS；双击托盘图标或右键“显示主界面”恢复，托盘右键“退出软件”才执行退出清理。托盘图标只在已最小化到托盘时显示；主窗口正常显示、普通最小化到任务栏或恢复主界面后都不得显示托盘图标。隐藏时不要切换 `ShowInTaskbar`（会重建可见窗口句柄并造成闪顿）；隐藏期间跳过主界面表格重绘，恢复时立即用当前状态刷新主界面。

## 角色信息只读调查

- 现有 DPS API 的玩家字段只包含角色名，不包含职业名。
- 当前角色对象 `characterInfo` 已确认可只读读取：
  - `+0x30`：角色名（本次为“驱魔师”）
  - `+0x78`：另一项显示文本（本次为“团团团”）
  - `+0x20 / +0x24 / +0x28`：职业相关编号（本次为 `4 / 3 / 1`）
  - `+0x38`：等级（本次为 `70`）
- IL2CPP 字符串读取格式：字符串对象 `+0x10` 为长度，`+0x14` 起为 UTF-16 文本。
- “龙斗士”已在 DNFC 只读内存中作为长度为 3 的 IL2CPP 字符串找到，但尚未确认其到当前角色字段的稳定绑定，不能声称 API 已经能可靠返回职业名。
- 职业信息后续扩展必须保持只读；未确认字段映射前不要用角色名推断职业。

## 构建与验证

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

构建脚本编译 `src\*.cs`，复制并屏蔽发布目录中的后端 `ReadRoomState`，不改动游戏数据。发布后验证主程序、缓存助手和后端文件存在，且后端哈希符合构建脚本校验。

聊天输入恢复回归测试：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run-repeater-recovery.ps1
```

测试验证：关闭游戏聊天后持续按住的连发键会恢复；聊天中输入过的按键不会误触发；切到其他程序后返回必须重新按键。
