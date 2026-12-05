# ResoStretch · 分辨率快捷切换器

[![release](https://img.shields.io/github/v/release/2778277877778/ResoStretch?label=release)](https://github.com/2778277877778/ResoStretch/releases/latest)
[![license](https://img.shields.io/github/license/2778277877778/ResoStretch)](LICENSE)
[![platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-0078D6)](https://github.com/2778277877778/ResoStretch/releases/latest)

> 一个 62 KB 的 Windows 绿色小工具：**按一下热键就把屏幕切到 1600×1200（或任意 4:3 分辨率），再按一下回到 2K。**
> 专为「打游戏要 4:3 拉伸」这类需求做的。

不需要安装 .NET SDK、不需要 Visual Studio、不需要管理员权限、不写注册表。

```
Ctrl+Alt+1   桌面原生（2K）
Ctrl+Alt+2   1600×1200  4:3
Ctrl+Alt+3   1280×960   4:3
Ctrl+Alt+4   1024×768   4:3
Ctrl+Alt+0   强制回到原始分辨率
```

---

## 为什么不用现成的

Windows 自带的显示设置要鼠标点四五下，而且没有热键；显卡驱动面板更重。打游戏前后各切一次，很烦。
这个工具就是把这套流程压成**一个全局热键**。

---

## 特性

- **全局热键**：在任何程序里（包括全屏游戏）都能触发
- **托盘菜单**：不想记热键就双击托盘图标点一下
- **任意分辨率**：内置常用 4:3 / 5:4 预设，也能手填任意宽高与刷新率
- **刷新率自动**：选「自动」时尽量沿用你当前的高刷（比如 2K 144Hz → 4:3 也挑 144Hz）
- **多显示器**：可选目标屏幕
- **不写注册表**：用的是「临时显示模式」，重启电脑自动回到原来的分辨率
- **切换前自检**：内置 `CDS_TEST`，提前告诉你这块屏的驱动到底支不支持某个分辨率
- **失败可退**：切到显示器不支持的模式，Windows 15 秒内自动恢复；`Ctrl+Alt+0` 随时强制还原
- **零依赖**：单文件 exe，只用到 Windows 自带的 .NET Framework 4.x

---

## 快速开始

### 方式一：自己编译（需要 Windows 自带的 csc，任何 Win10/11 都有）

```powershell
git clone https://github.com/2778277877778/ResoStretch.git
cd ResoStretch
powershell -ExecutionPolicy Bypass -File build.ps1
```

产物在 `dist\ResoStretch.exe`，直接双击运行即可。

### 方式二：直接下载预编译版

到 **[Releases](https://github.com/2778277877778/ResoStretch/releases/latest)** 下载 `ResoStretch.exe`，双击即用（Windows 10 / 11，无需安装任何运行库）。

编译产物不进仓库（仓库只存源码），Release 里的 exe 由仓库中的 `build.ps1` 编译，并附带 SHA256 校验值。

### 第一次运行

1. **先让桌面处于你平时的正常分辨率**（程序会把它记成「原始分辨率 / 还原点」）
2. 双击 `ResoStretch.exe`，右下角出现托盘图标
3. 点「配置」页里的某一项，或直接按热键

---

## 界面

四个页签：

| 页签 | 作用 |
|---|---|
| **配置** | 分辨率配置列表，双击即切换；可增删改、调顺序、改热键 |
| **诊断** | 当前模式、该屏所有可用模式、常用 4:3 分辨率的真实可用性检测、一键生成诊断报告 |
| **设置** | 开机自启、启动最小化、切换后最小化、还原热键 |
| **帮助** | 使用说明与 A 卡设置步骤 |

配置存在 exe 同目录的 `ResoStretch.ini`，纯文本，可以直接用记事本改。

---

## A 卡（AMD）需要的一次性设置

**切过去但是两边有黑边** —— 分辨率其实已经切成功了，剩下的是「缩放方式」的问题，跟本工具无关。
在驱动里设一次，永久有效：

1. `AMD Software: Adrenalin Edition` → 齿轮（设置）→ **显示器**
2. 打开 **GPU 缩放**，缩放模式选 **全屏 / Full Panel**（不要选「保持宽高比」）
3. 显示器 OSD 菜单里的「画面比例」也设成 **全屏 / 16:9**（不要设 4:3 / 自动）

设完再切 1600×1200，就是铺满整块屏幕的真实拉伸。

**提示「不支持」** —— 驱动里没有这个分辨率（很多 2K 显示器默认只给 16:9 模式）：

`AMD Software → 设置 → 显示器 → 自定义分辨率 → 新建 1600×1200 @ 60Hz`

加好回到工具的「诊断」页点「全部检测一次」，状态变绿即可。嫌麻烦可以直接用 1280×960（同样是 4:3，多数驱动自带）。

> N 卡 / I 卡同理，对应的是 NVIDIA 控制面板的「缩放 → 全屏」、Intel 显卡中心的「缩放 → 拉伸到全屏」。

---

## 命令行

```
ResoStretch.exe                   打开图形界面
ResoStretch.exe list              列出所有显示器与可用分辨率
ResoStretch.exe test              检测每个配置能否切换（返回码 0 = 可用）
ResoStretch.exe apply 1600x1200   直接切换（也接受配置名或序号）
ResoStretch.exe restore           恢复原始分辨率
ResoStretch.exe diag              生成诊断报告 diag.txt
ResoStretch.exe selftest [目录]   离屏渲染全部界面并输出控件树（开发用）
```

适合塞进批处理：

```bat
@echo off
start "" "D:\Tools\ResoStretch\ResoStretch.exe" apply 1600x1200
start "" "D:\Games\cs2.exe"
```

---

## 工作原理

核心就三个 Win32 API：

```
EnumDisplaySettings   枚举驱动实际支持的模式（含每种分辨率的可用刷新率）
ChangeDisplaySettingsEx(CDS_TEST)   只测试，不改变
ChangeDisplaySettingsEx(flags = 0)  临时切换（不写注册表）
```

几个实现上的取舍：

- **优先用 EnumDisplaySettings 枚举出来的 `DEVMODE` 去切换**，而不是自己拼一个。驱动返回的结构里带了额外的时序字段，自己拼容易被拒。
- 只有驱动模式表里查不到目标分辨率时，才退化成手工拼 `DEVMODE`（`DM_PELSWIDTH | DM_PELSHEIGHT | DM_BITSPERPEL`）再试一次 —— 有些驱动能接受这种「自定义时序」。
- **`flags = 0` 而不是 `CDS_UPDATEREGISTRY`**：临时模式，重启自动还原，避免把用户机器切成一个开不了机的分辨率。想要持久化可以在编辑配置里勾「重启后保持」。
- `hz = 0` 表示「自动」：在所有候选模式里挑不超过当前刷新率的最高档，这样从 144Hz 切到 4:3 不会掉到 60Hz。
- 界面按 `Graphics.DpiX / 96` 手工等比缩放（150%/200% 缩放时不会糊也不会裁字），没有用 WinForms 的自动缩放。

---

## 目录结构

```
ResoStretch/
├── src/ResoStretch.cs      # 全部源码，单文件约 2400 行
├── build.ps1               # 编译脚本（csc + 动态生成图标）
├── 使用说明.txt             # 给最终用户的说明
└── README.md
```

`build.ps1` 会把图标用 `System.Drawing` 画出来再拼成 `.ico`，然后用 Windows 自带的 `csc.exe` 编成单文件 exe。

---

## 已知限制

- **改不了 GPU 缩放**：缩放模式属于显卡驱动设置，公开 API 没有稳定的写入方式（ADL 的接口跨驱动版本不稳定，写注册表又容易把驱动搞坏），所以这块交给用户一次性在驱动面板里设置。
- **独占全屏的游戏以游戏内分辨率为准**：桌面切到 4:3 只对「无边框/窗口化」的游戏直接生效；独占全屏请在游戏里也选 1600×1200，再靠 GPU 缩放拉满。
- **DPI 变更后不重新布局**：用系统级 DPI 感知，跨不同缩放比例的显示器拖动窗口时由系统位图缩放，不重新排版。
- 只测过 Windows 11；Windows 10 上应该同样可用（API 都是 Vista 就有的）。

---

## License

MIT
