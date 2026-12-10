# 铜雀（TongQue）· 应用锁技术规格

| 项 | 值 |
|---|---|
| 版本 | 0.3 |
| 日期 | 2026-12-10 |
| 目标 | Windows 11（22H2+），x64 |
| UI | WinUI 3 / Windows App SDK 2.7.2 |
| 运行时 | .NET 10（`net10.0-windows10.0.26100.0`） |
| 配套文档 | `design.md`（UI/UX） |
| 命名约定 | 产品名「铜雀」；代码与路径一律用 `TongQue`（exe、命名空间、配置目录、任务名） |

---

## 1. 范围

### 1.1 v1 做

- 后台监听前台窗口，命中规则时在每个显示器上铺全屏遮罩。
- PIN 解锁、错误冷却、密保问题重置、备用恢复码。
- 每条规则可选的独立 PIN（主 PIN 不能解锁）。
- 规则管理（exe 路径、商店应用包身份）。
- 托盘、暂停、开机自启、单实例、退出保护。
- 本地配置与日志，不联网。

### 1.2 v1 不做

- 不阻止程序启动（不做 ACL / IFEO / 驱动）。
- 不杀进程（v1.1 再评估）。
- 不做 Windows 服务看门狗（v2）。
- 不做多用户、云同步、时间表。
- 不声称防破解。

### 1.3 明确的能力边界

- 同一管理员账户可以通过任务管理器、安全模式、删除配置绕过。
- 密保问题只能防“随手乱试”，防不住熟悉你的人；限次 + 冷却 + 文案明示。
- 独占全屏（exclusive fullscreen）游戏可能盖不住。
- MSIX 商店应用的识别存在不确定性，见 §6.3。

## 2. 术语

| 术语 | 含义 |
|---|---|
| 规则（rule） | 一条“要锁的对象”，类型为 exe 或 packaged |
| 命中（hit） | 前台窗口所属进程与某条启用规则匹配 |
| 遮罩（overlay） | 覆盖整个显示器的置顶窗口 |
| 解锁会话（unlock session） | 解锁后绑定该进程：只要进程还活着且有可见窗口就不再遮罩；窗口关闭或进程退出后作废 |
| 暂停（pause） | 全局临时停止锁定 |
| 密保问题 | 首次设置时选择/自定义的问题，用于忘记 PIN 时重置 |
| 独立 PIN | 单条规则自己的 PIN；设置后主 PIN 不能解锁该规则 |
| 受限模式 | 未提权运行，无法处理提权目标 |

## 3. 平台与工具链事实（本机实测）

| 项 | 实测值 | 影响 |
|---|---|---|
| 系统 | Windows 11 家庭版，10.0.26300 / 26H2 | 无 gpedit/AppLocker/Assigned Access |
| .NET SDK | 10.0.403；WindowsDesktop 运行时 10.0.14 | 目标框架 `net10.0-windows10.0.26100.0` |
| WinUI 模板 | `dotnet new winui-navview` 可用 | 可纯 CLI 开发 |
| 模板默认包 | `Microsoft.WindowsAppSDK 2.7.2`、`Microsoft.Windows.SDK.BuildTools 10.0.28000.3231` | 构建实测通过（27s，0 警告） |
| 本机 WinAppRuntime | 已装 1.1/1.3/1.4/1.5/1.6/1.7，**无 2.7** | 必须自包含发布，或改用 1.7 |
| NuGet | 直连 302；代理 `127.0.0.1:7892` 返回 200 | 还原时设置 `HTTP(S)_PROXY` |
| IDE | 无 VS / Rider / VS Code，只有 `dotnet` CLI | 全部用命令行构建 |
| 当前令牌 | 非提权；Administrators 为 deny-only | 装自启、提权能力需 UAC |
| Smart App Control | 关闭 | 未签名 exe 不会被它拦 |
| Secure Boot | 开；HVCI 关 | 驱动路线不作为 v1 选项 |
| Defender | 实时保护开 | 避免会被判定为恶意的进程终止/注入行为 |

> 结论：**WinUI 3 + 未打包（unpackaged）+ 自包含（self-contained）** 是本机唯一稳妥组合。
> 模板默认生成 MSIX 打包工程，但打包应用无法以管理员权限运行，与“任务计划最高权限启动”冲突。

## 4. 架构

### 4.1 总体

```text
[任务计划程序 · 登录时 · 最高权限]
        │ 启动
        ▼
┌─ TongQue.exe（单进程 · 用户会话）─────────────┐
│ AppHost                                       │
│   ├─ ForegroundWatcher → RuleEngine → OverlayManager
│   ├─ TrayIcon                                 │
│   ├─ SettingsStore                            │
│   └─ UnlockService → SettingsStore            │
└───────────────────────────────────────────────┘
        │
        ▼
%LOCALAPPDATA%\TongQue\settings.json
```

### 4.2 组件

| 组件 | 职责 | 关键实现 |
|---|---|---|
| `AppHost` | 启动顺序、单实例、异常兜底、日志 | `AppInstance`/命名互斥体；`UnhandledException` 记录后退出 |
| `ForegroundWatcher` | 监听前台变化 | `SetWinEventHook(EVENT_SYSTEM_FOREGROUND, WINEVENT_OUTOFCONTEXT\|WINEVENT_SKIPOWNPROCESS)` + 500ms 轮询兜底 |
| `ProcessResolver` | hwnd → pid → 身份 | `GetWindowThreadProcessId` + `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` + `QueryFullProcessImageName` |
| `RuleEngine` | 匹配、暂停、去抖 | 纯函数，可单测；规则路径大小写不敏感、去长路径前缀 |
| `OverlayManager` | 每个显示器一层遮罩、显隐、置顶 | WinUI `Window` + `AppWindow`；`DisplayArea` 取边界 |
| `UnlockService` | PIN/密保答案校验、错误计数、冷却、重置 | `Rfc2898DeriveBytes`（PBKDF2-SHA256） |
| `SettingsStore` | 读写配置、原子替换、迁移 | `%LOCALAPPDATA%\TongQue\settings.json` |
| `TrayIcon` | 托盘图标与菜单 | `Shell_NotifyIcon` + 自绘置顶弹层（不依赖前台所有权；无第三方包） |
| `AutostartManager` | 创建/删除登录任务 | `schtasks` 或 Task Scheduler COM，`HighestAvailable` |

### 4.3 线程模型

- **UI 线程**：WinUI 对象、遮罩、`SetWinEventHook` 注册（回调在注册线程的消息循环上派发）。
- 回调内**只做三件事**：取 `hwnd`、时间戳、`DispatcherQueue.TryEnqueue` 投递。禁止在回调里 `OpenProcess`/查路径（会阻塞消息泵）。
- **线程池**：解析进程身份、读取图标、写日志；结果回投 UI 线程。
- **去抖**：同一 `hwnd` 200ms 内只处理一次；`pid→path` 缓存 2 秒。
- 所有 UI 变更必须回到 UI 线程。

## 5. 功能需求

| ID | 需求 | 验收标准 |
|---|---|---|
| FR-01 | 首次运行设置 PIN（6 位，数字或英文字母，两次一致） | 不一致/长度不为 6 时禁止下一步；PIN 不以明文落盘 |
| FR-02 | 设置密保问题（5 个预设 + 自定义，答案 1–64 字；预设 1 为固定答案 9/4） | 问题与答案必填；答案只存哈希；问题文本明文存储以便显示 |
| FR-03 | 规则管理：添加 exe、从运行中列表添加、启用/禁用、删除 | 重复添加有行内提示；关闭（禁用）与删除都需 PIN，删除再二次确认 |
| FR-04 | 前台检测 | 切换到命中规则的窗口后，遮罩在 P95 ≤150ms 内出现 |
| FR-05 | 遮罩显示 | 覆盖所有显示器（含任务栏区域）；Esc/Alt+F4 无效 |
| FR-06 | 解锁 | PIN 正确后遮罩 ≤200ms 消失；本次打开期间（同一进程、窗口仍存在）不再遮罩；窗口关闭/进程退出后再打开重新上锁 |
| FR-07 | 错误与冷却 | PIN：5 次 → 30 秒，再 5 次 → 5 分钟；密保答案单独计数：5 次 → 5 分钟 |
| FR-08 | 暂停 | 托盘暂停需 PIN；到期自动恢复；重启后清除“直到重启” |
| FR-09 | 退出保护 | 托盘退出需 PIN；关闭设置窗口不退出 |
| FR-10 | 开机自启 | 登录后 10 秒内**静默**启动（只驻留托盘、不弹窗）；以最高权限运行；失败可在设置页看到原因 |
| FR-11 | 单实例 | 第二次启动唤起已有实例并打开设置 |
| FR-12 | 配置与日志 | 配置原子写；日志按天滚动 1MB×3；不记录窗口标题 |
| FR-13 | 忘记 PIN：密保问题重置 | 答对后设置新 PIN（有独立 PIN 时只重置该规则）并立即解锁；答错 5 次 → 5 分钟冷却；未配置问题时只显示恢复码入口 |
| FR-14 | 备用恢复码（可选） | 生成后只展示一次；重新生成使旧码失效；无恢复码时不显示入口 |
| FR-15 | 单条规则的独立 PIN | 可设 6 位独立 PIN（数字或英文字母）；主 PIN 不能解锁该规则；重置只影响该规则；删除规则同时删除其 PIN |

## 6. 检测与规则

### 6.1 事件

- 主事件：`EVENT_SYSTEM_FOREGROUND (0x0003)`。
- 标志：`WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS`。
- 兜底：每 500ms 调 `GetForegroundWindow()` 对比，处理事件丢失（全屏切换、UAC 返回等）。
- 窗口最小化/桌面切换：前台变成 `explorer.exe` 或 `ShellExperienceHost.exe` 时按“无命中”处理。

### 6.2 忽略清单（永不锁定）

- 本进程及其窗口。
- `explorer.exe`、`ShellExperienceHost.exe`、`StartMenuExperienceHost.exe`、`SearchHost.exe`、`LockApp.exe`、`LogonUI.exe`、`dwm.exe`、`TextInputHost.exe`。
- 无窗口/无 pid 的句柄。
- 注意：**不要忽略 `Taskmgr.exe`**（锁任务管理器没有意义，也拦不住）。

### 6.3 商店应用（MSIX）识别

- 前台窗口常属于 `ApplicationFrameHost.exe`，需要解析其托管的真实应用。
- v1 方案（M2 需先 spike 验证）：
  1. 取前台窗口 pid；若为 `ApplicationFrameHost.exe`，枚举其子窗口，逐个 `GetWindowThreadProcessId`，取有包身份的子进程。
  2. 对候选进程调用 `GetApplicationUserModelId`，得到 AUMID；与规则的包身份比较。
- 失败兜底：该规则标记为“仅按窗口标题匹配”（默认关闭，需用户显式开启），并在 UI 说明限制。
- 若 spike 失败：v1 只支持 exe 规则，商店应用规则置灰并解释；不阻塞其他功能。

### 6.4 匹配规则

- exe：规范化后的完整路径，`OrdinalIgnoreCase` 比较；不接受只写文件名。
- packaged：`PackageFamilyName` 或 AUMID 精确匹配。
- 解锁会话：解锁成功后记录 `unlockedPid[ruleId] = 目标 pid`；前台事件时若规则命中且 pid 相同、进程仍存活、仍有可见顶层窗口，则放行。进程退出或窗口全关时作废（切走再切回不算关）。不按时间重锁。
- 暂停：`pausedUntil` 为全局；命中直接放行。
- 去抖：同一进程 200ms 内只触发一次遮罩。
- 遮罩显示期间：
  - 前台切到其它程序（通知/输入法/外壳/桌面）→ 遮罩保持不动（收起会形成 0.5 秒抖动环）。
  - 打开铜雀自己的窗口（设置、对话框、托盘菜单）→ 收起遮罩让路，保证设置页可输入；切回被锁程序时重新遮罩。
  - 遮罩自己被重新激活 → 忽略。
  - 目标进程退出 → 隐藏。

### 6.5 未提权时的行为

- 仍可监听与遮罩（`SetWinEventHook` 不需要提权）。
- 对高完整性进程，`OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` 可能失败：按“未知进程”处理，不误锁，记 debug 日志。
- 设置页显示“受限模式”警告条。

## 7. 遮罩规格

| 项 | 规格 |
|---|---|
| 窗口 | WinUI `Window`，`AppWindow` 去除边框与标题栏，`IsAlwaysOnTop=true`，`IsShownInSwitchers=false` |
| 边界 | 每个 `DisplayArea.OuterBounds`（物理像素），覆盖任务栏 |
| 数量 | 每个显示器一个；启动时预创建并隐藏，显示器变化 500ms 内重建 |
| 激活 | 仅主屏（目标窗口所在屏）`Activate()` 并聚焦 PIN；副屏加 `WS_EX_NOACTIVATE` |
| 置顶维持 | 显示期间每 1s `SetWindowPos(HWND_TOPMOST, SWP_NOMOVE\|SWP_NOSIZE\|SWP_NOACTIVATE)` |
| 关闭拦截 | `AppWindow.Closing` 置 `Cancel=true`；`KeyDown` 吞掉 Esc |
| 输入 | 无可见输入框；物理键盘直接输入，输满 6 位自动提交；Backspace 删除；错误抖动+变红；Esc 无效 |
| PIN 来源 | 规则有独立 PIN 时只认它（主 PIN 无效）；否则用全局 PIN；错误冷却按规则计数 |
| 错误反馈 | 抖动 200ms；错误文案 LiveRegion 播报 |
| 忘记 PIN | 主屏遮罩底部链接，打开 `ContentDialog`；两步：密保问题 → 新 PIN；可切换恢复码 |
| 隐藏 | `AppWindow.Hide()`，实例复用 |
| 透明度 | 不透明（`#F2000000`），禁用点击穿透 |

## 8. 配置与数据

### 8.1 位置

```text
%LOCALAPPDATA%\TongQue\
├── settings.json
├── settings.bad.json        # 解析失败时的备份
└── logs\app-yyyyMMdd.log
```

### 8.2 Schema（v1）

```json
{
  "version": 1,
  "pin": {
    "algo": "PBKDF2-SHA256",
    "iterations": 200000,
    "salt": "base64",
    "hash": "base64"
  },
  "securityQuestion": {
    "question": "我小学的名字是？",
    "custom": false,
    "iterations": 200000,
    "salt": "base64",
    "hash": "base64"
  },
  "recovery": null,
  "rules": [
    {
      "id": "8b1c...",
      "kind": "exe",
      "match": "C:\\Program Files (x86)\\Steam\\steam.exe",
      "name": "Steam",
      "enabled": true,
      "pin": null
    },
    {
      "id": "0f2a...",
      "kind": "package",
      "match": "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App",
      "name": "计算器",
      "enabled": true
    }
  ],
  "pausedUntil": null,
  "pinLength": 6,
  "autostart": true,
  "logLevel": "info"
}
```

- `recovery` 为 `null` 表示未生成备用恢复码，UI 不显示该入口。
- `rules[].pin` 为 `null`/缺省时用全局 PIN；非空对象（同 `pin` 结构）表示该规则独立 PIN。
- 写入：同目录 `.tmp` → `File.Replace`（保留 `.bak`），失败重试 3 次。
- 读取失败：原文件改名 `settings.bad.json`，以默认值启动并提示。
- 迁移：`version` 递增时在 `SettingsStore` 内做显式迁移函数。

## 9. 安全设计

| 项 | 方案 |
|---|---|
| PIN 存储 | PBKDF2-HMAC-SHA256，200,000 次，16B salt，32B 输出；`CryptographicOperations.FixedTimeEquals` 比较 |
| 独立 PIN | 每条规则独立哈希（同 KDF）；主 PIN 不能解锁；重置只影响该规则 |
| 密保答案 | 同一 KDF；校验前规范化：全角转半角 → `Trim` → 连续空白折叠 → `ToLowerInvariant`；长度 1–64 |
| 密保问题 | 明文存储（需要显示）；预设 5 条内置，自定义 2–50 字；首次设置提示不要填写敏感信息 |
| 预设 1（矩阵乘法） | 固定答案 `9/4`，同时接受 `2.25`；比较前全角转半角、去空格 |
| 重置限次 | 答案错误 5 次 → 5 分钟冷却；与 PIN 错误计数分开 |
| 恢复码 | 8 位 Crockford Base32，同样 PBKDF2 存储；可选；重新生成即失效旧码 |
| 设置入口 | 不需要 PIN；关闭/删除规则、独立 PIN、修改 PIN/密保、清空规则、暂停、退出仍需 PIN |
| 暂停/退出 | 需 PIN；错误计数与冷却与解锁共用 |
| 日志 | 只记录进程名/规则 id/时间/“PIN 已重置”事件；不记录窗口标题、答案或 PIN |
| 网络 | 无任何网络请求 |
| 威胁模型 | **不防**同账户管理员、安全模式、文件删除；关于页明示 |

## 10. 提权、自启、单实例

- 清单 `app.manifest`：`asInvoker`（避免每次手动启动弹 UAC）。
- 自启：任务计划程序，`<RunLevel>HighestAvailable</RunLevel>`，`<Trigger><LogonTrigger><Delay>PT10S</Delay></LogonTrigger></Trigger>`。
- 创建/删除任务需要管理员：由设置页按钮触发一次 UAC（`ShellExecute` `runas` 调用自身 `--install-autostart`）。
- 单实例：`AppInstance.FindOrRegisterForKey("TongQue.Main")`；已存在则重定向激活设置窗口。
- 提权检测：`WindowsPrincipal.IsInRole(Administrator)`；失败进入受限模式。

## 11. 性能与可靠性

| 指标 | 预算 |
|---|---|
| 启动到待命 | ≤ 2s（不含登录后 10s 延迟） |
| 事件回调 | ≤ 2ms（只投递） |
| 遮罩显示 | ≤ 150ms P95（预创建窗口） |
| 空闲 CPU | < 1% |
| 工作集 | < 200MB（WinUI 3 基线约 80–120MB） |
| 配置写入 | 原子；失败不影响运行 |
| 崩溃 | 顶层异常记录后退出；下次登录自启恢复 |

## 12. 构建与发布

### 12.1 工程属性（覆盖模板默认）

```xml
<WindowsPackageType>None</WindowsPackageType>
<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>
<EnableMsixTooling>false</EnableMsixTooling>
<Platforms>x64</Platforms>
<RuntimeIdentifier>win-x64</RuntimeIdentifier>
<ApplicationManifest>app.manifest</ApplicationManifest>
```

### 12.2 还原（本机网络）

```bat
set HTTP_PROXY=http://127.0.0.1:7892
set HTTPS_PROXY=http://127.0.0.1:7892
dotnet restore
```

### 12.3 构建与发布

```bat
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true ^
  -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true ^
  -o publish
```

- 产物是**文件夹**，不是单文件：WinUI 3 自包含 + 单文件存在资源加载问题，v1 用 onedir + zip。
- 未签名 → SmartScreen 首次运行提示；签名留到 v1.1。

### 12.4 发布前验证

1. `publish\TongQue.exe` 双击可启动（会提示 UAC 仅当需要提权操作时）。
2. 任务计划创建成功：`schtasks /Query /TN TongQue`。
3. 锁定记事本 → 解锁 → 注销重登 → 自启生效。
4. 忘记 PIN → 密保问题 → 新 PIN → 解锁成功。

## 13. 测试计划

### 13.1 单元

- `RuleEngine`：路径规范化、大小写、重复规则、暂停优先级。
- `PinHasher`：固定向量、错误 PIN、迭代参数。
- `AnswerNormalizer`：首尾空格、连续空白、英文大小写、全角字符转半角。
- 预设 1：`9/4`、`2.25`、`９／４` 均通过；错误答案拒绝。
- `SettingsStore`：坏 JSON、原子写失败、版本迁移（无密保问题的旧配置）。

### 13.2 集成

- 启动一个靶子进程（`notepad.exe` 或专用 stub），切前台，断言遮罩窗口存在（UIA 或 `PrintWindow` 截图）。
- 输入 PIN → 断言遮罩隐藏；停留 30 秒、切走再切回同一窗口都不再出现；关闭目标窗口（进程仍存活）后重新显示窗口则出现；目标进程退出后再启动则出现。
- 连续错误 → 断言冷却倒计时。
- 忘记 PIN：答对 → 新 PIN → 直接解锁；答错 5 次 → 冷却；无问题配置 → 只显示恢复码。
- 独立 PIN：给规则 A 设独立 PIN，主 PIN 解锁失败；规则 B 仍用主 PIN；重置只影响 A。

### 13.3 手工矩阵

| 项 | 用例 |
|---|---|
| 显示 | 单屏/双屏、100%/150% DPI、深/浅/高对比度 |
| 输入 | 物理键盘、触摸键盘、粘贴被禁 |
| 应用 | exe、商店应用、提权程序、全屏游戏 |
| 生命周期 | 注销重登、重启、睡眠唤醒、显示器热插拔 |
| 异常 | 配置损坏、日志目录只读、任务计划创建失败、密保答案冷却 |

### 13.4 绕过测试（记录预期，不修）

| 方式 | 预期 |
|---|---|
| 任务管理器结束 TongQue | 遮罩消失（v1 无自保护） |
| 安全模式 | 不启动 |
| 删除 `settings.json` | 回到首次引导 |
| 另一管理员账户 | 不受影响 |
| 猜中密保答案 | 可重置（限次 + 冷却，不声称安全） |

## 14. 里程碑

| 里程碑 | 内容 | 验收 |
|---|---|---|
| M0 工具链 spike（0.5 天） | unpackaged + self-contained 的 WinUI 3 空壳，能提权启动 | `dotnet publish` 产物可运行；窗口显示 |
| M1 骨架 + 规则/独立 PIN（1.5 天） | 单实例、配置（含 `rules[].pin`）、全局 PIN、密保问题、最小规则管理（添加/删除/启停）、独立 PIN 设置、托盘 spike | 添加两条规则（其中一条独立 PIN），重启后仍生效；能改/清除独立 PIN；托盘菜单可用 |
| M2 核心闭环（1–2 天） | 前台监听 + 遮罩 + 按规则选择 PIN 解锁 + 解锁会话 | 独立 PIN 规则：主 PIN 失败、自身 PIN 成功；普通规则：主 PIN 成功 |
| M3 完整设置（1 天） | 搜索、商店应用、重置流程、暂停、退出保护、自启 | FR-01…FR-15 全部可演示 |
| M4 收尾（0.5 天） | 日志、异常态、打包、验收清单 | 发布包可运行；设计验收清单全过 |

> 2026-12-10 范围调整：除“打包 / GitHub / Release”外，M2–M4 的功能实现并入 M1 一并完成；M4 只留打包与发布。

## 15. 风险与未决

| 风险 | 影响 | 缓解 |
|---|---|---|
| WinUI 3 无内置托盘 | 托盘要用 P/Invoke，工作量不确定 | M1 先 spike；失败则降级“最小化到任务栏” |
| 商店应用识别 | 可能锁不到计算器/记事本新版本 | M2 spike；失败则 v1 只支持 exe 并明示 |
| 自包含 + 未打包组合 | 模板默认 MSIX，需要改工程属性 | M0 先验证，失败回退到 1.7 框架依赖 |
| NuGet 网络 | 还原失败 | 代理 7892；必要时离线包 |
| 密保问题被熟悉的人猜中 / 固定答案可被搜索 | 重置被绕过 | 限次 + 5 分钟冷却 + 文案明示；固定答案题仅作演示/自用 |
| 9/4 结论仍是预印本 | 若被学界修订，预设 1 的答案过时 | 文案注明出处；后续版本更新接受的答案形式 |
| 独立 PIN 忘记 | 单个应用被锁死 | 密保问题只重置该规则；设置页显示锁形标记；文案提示 |
| 独占全屏 | 遮罩不可见 | 文档写明；v1.1 评估超时关闭 |
| Defender 误报 | 分发受阻 | v1 不做进程终止/注入，降低嫌疑 |
| 任务计划引号/权限 | 自启失败 | 用 XML 定义任务，安装时校验并回显错误 |

## 16. 设计决策记录

| ID | 决策 | 理由 |
|---|---|---|
| D1 | 未打包（unpackaged）而非 MSIX | 打包应用不能以管理员运行；自启需要最高权限 |
| D2 | 自包含而非框架依赖 | 本机只装了 WinAppRuntime 1.7，模板依赖 2.7 |
| D3 | 单进程 v1 | 服务在 session 0 无法显示 UI/监听桌面事件；先闭环 |
| D4 | 仅遮罩，不杀进程 | 降低 Defender 误报与权限复杂度；v1.1 再评估 |
| D5 | 设置可直接打开；危险操作单独验 PIN | 关闭/删除/改 PIN 等已各自把关，进门锁已冗余 |
| D6 | 遮罩覆盖任务栏与所有显示器 | 防止从开始菜单/第二屏继续使用被锁程序 |
| D7 | 托盘用 Win32 `Shell_NotifyIcon` | 不引入第三方包，减少依赖与供应链风险 |
| D8 | 密保问题为主恢复路径，恢复码降为可选备用 | 用户更容易记住自己设的问题；恢复码易丢，只作兜底 |
| D9 | 重置对话框内完成“验证 → 新 PIN”两步 | 不跳转到设置窗口，避免被锁程序在后台获得操作窗口 |
| D10 | 预设第 1 题用固定答案 9/4 | 用户指定；便于演示；公开答案不构成安全凭据，仍受限次与冷却保护 |
| D11 | 每条规则可选独立 PIN，主 PIN 不能解锁 | 用户要求做进 M1；保证“分密码”不是伪分离 |

## 17. 待定

- 图标设计（名称已定为「铜雀」）。
- 预设 1 的依据（2026-11-24 OpenAI 预印本）若被学界修订，同步更新文案与接受的答案形式。
- v1 是否提供“超时自动关闭被锁程序”开关。
- 是否支持 Windows 10（WinUI 3 可运行，但 Mica/圆角表现不同）。
- 是否需要便携模式（配置放程序目录）。
