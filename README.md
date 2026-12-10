# 铜雀（TongQue）

<img src="docs/icon.png" width="132" align="right" alt="铜雀图标">

一个**只做遮挡**的 Windows 应用锁：前台切到被锁的程序，就整屏盖上一层遮罩，输入 6 位 PIN 才放行。

名字取自杜牧《赤壁》：「东风不与周郎便，铜雀春深锁二乔。」

家里弟弟叫**周可**，所以仓库描述顺手谐音成了「东🍃不与周可便，TongQue春深🔒二乔」；引用原诗时仍用「周郎便」。

## 三条边界

1. 只是「盖住屏幕」，不会让程序停止运行——声音、下载、联网照旧。
2. 任务管理器可以结束本程序，安全模式可以绕过；**它不是安全软件，不防破解**。
3. 忘记 PIN 可以用密保问题、备用恢复码，或删掉配置文件重置。

## 功能

- **锁什么**：任选 exe，或商店应用（按 AUMID / PFN 精确匹配）。
- **怎么锁**：`SetWinEventHook` 监听前台切换 + 500 ms 轮询兜底；每个显示器一块 borderless 全屏遮罩，置顶、不进任务切换器，每秒重申。
- **怎么解**：固定 **6 位 PIN**（数字或字母，PBKDF2-SHA256 200k）。遮罩上没有可见输入框，只回显 6 个圆点；输满自动提交，错误抖动变红并清空。
- **独立 PIN**：单条规则可以有自己的 PIN，没有则用主 PIN。
- **防试探**：连续错误按规则冷却（5 次 → 30 秒，10 次 → 5 分钟），密保答案错误 5 次锁 5 分钟。
- **解锁会话**：解锁一次即可一直使用该程序，直到它的窗口关闭或进程退出；再次打开会重新上锁。
- **忘记 PIN**：密保问题，或 8 位恢复码（Crockford Base32）；重设后直接解锁。
- **退出程序**：向被锁应用发 `WM_CLOSE`（保留它的保存对话框），10 秒未退出则重新锁定。
- **规则管理**：文件选择、从运行中选择（含商店应用与已最小化到托盘的）、搜索、启停、删除、独立 PIN、清空。
- **托盘**：左键开设置，右键暂停（15 分钟 / 1 小时 / 直到重启）、恢复、退出；自绘菜单，不会被其它窗口顶掉。
- **自启**：计划任务（登录后延迟 10 秒，`--silent` 静默驻留托盘，需要 UAC）。
- **首次引导**：5 步——边界声明 → PIN → 密保问题 → 选程序 → 开机自启。
- **隐私**：不联网、不上传；日志不记录窗口标题、PIN 和密保答案。

## 目录结构

```
TongQue/
├── docs/           设计与规格（design.md / spec.md 为权威文档）
├── src/TongQue/    WinUI 3 源码（.NET 10 / Windows App SDK 2.7）
├── tools/          图标生成（SVG → 逐尺寸 PNG → 多尺寸 ICO）
└── publish/        发布产物（git 忽略）
```

## 构建与运行

需要 .NET 10 SDK 与 Windows App SDK 2.7。

```bat
dotnet build src\TongQue\TongQue.csproj -c Debug -p:Platform=x64
```

发布（**先退出正在运行的 TongQue.exe**，否则 apphost 复制失败）：

```bat
dotnet publish src\TongQue\TongQue.csproj -c Release -r win-x64 --self-contained true ^
  -p:Platform=x64 -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true -o publish
```

产物是 onedir（`publish\TongQue.exe`，约 280 MB），不是单文件——WinUI 的资源按目录组织，压成单文件会丢。

## 运行时文件

| 项 | 位置 |
|---|---|
| 配置 | `%LOCALAPPDATA%\TongQue\settings.json` |
| 日志 | `%LOCALAPPDATA%\TongQue\logs\app-yyyyMMdd.log`（按天滚动） |
| 计划任务 | `TongQue` |
| 单实例键 | `TongQue.Main` |

## 测试参数

| 参数 | 作用 |
|---|---|
| `--smoke` | 窗口放到屏幕外且不抢焦点，供自动化验收 |
| `--smoke-activate` | 离屏窗口也走真实的抢前台/聚焦路径（会短暂抢一次前台） |
| `--lock-test <exe路径\|package:AUMID>` | 固定前台目标，忽略真实前台变化；路径含空格要加引号 |
| `--lock-test-pid <pid>` | 配合 `--lock-test` 指定目标 pid |
| `--silent` | 静默启动，只驻留托盘（计划任务用） |
| `--install-autostart` / `--remove-autostart` | 由 UAC 拉起的高权限实例创建/删除计划任务后退出 |

## 状态

已实现并通过本机验收（UIA + 日志）：exe 与商店应用遮罩、主 PIN 与独立 PIN、解锁会话（窗口关闭后重新上锁）、密保/恢复码重置、6 位自动提交与错误抖动、遮罩焦点与回车、关闭/删除规则验 PIN、托盘菜单、静默启动与第二实例唤起。

尚未验证（手工矩阵）：独占全屏、多显示器/DPI 热插拔、睡眠唤醒，以及真实的登录自启（需要 UAC 与注销重登）。

## 图标

`tools/make_icon.py` 参数化绘制（青铜雀 + 青绿锈底），`tools/make_ico.py` 逐尺寸渲染并打包：

```bash
python tools/make_ico.py verd src/TongQue/Assets/AppIcon.ico docs/icon.png
```

## 许可

[MIT](LICENSE)
