# DeskIsle v1.0 开发记录

## 1.0.5 已部署

Folders 默认紧贴 WORK-AREA 左侧。升级前备份 layout.before-1.0.5.json，使用 --reset-folders 一次性清除默认 Folders 的手动位置和尺寸。普通启动保留手动布局。实测主屏两条标题栏分别从 X=1536、2048 开始，均宽 512，间隙为零。副屏位置、文件归属、桌面图标布局摘要及登录启动设置保持不变。

Release 编译零警告零错误，常规测试 115 项、含双屏窗口的完整测试 166 项及发布包自检通过。

## 1.0.4 已部署

Release 编译零警告零错误，常规测试 115 项通过，双屏 UI 套件 166 项通过。发布包通过 check.ps1。正常退出旧版后使用 --square-columns 一次性调整，后续登录使用原 --startup。已验证 34 条引用、各区模式、32 个桌面项目布局摘要与更新前一致。备份位于 %LOCALAPPDATA%\DeskIsle\layout.before-1.0.4-20261230-190422.json。

底栏方向按区保存，手动排序禁用方向键，置顶项保持优先。双击标题或空白处切换固定，交互控件排除。已检查窗口渲染，实际鼠标双击手感待体验。

已备份用户微调后的配置。日历原尺寸 233×352，剪贴板 262×764。按 7 列、每格 25×25、左右各 2 像素间距和总边距 12 计算，调整两列到 215 像素。保留各区高度。WORK-AREA 排序移到底栏，扩大双击固定范围。

## 1.0.3 双屏布局调整

已部署。旧布局备份为本机配置目录的 layout.before-1.0.3-20261230-185410.json。仅升级时使用一次 --balance-layout，正常启动不会重置手动调整。主屏三栏宽 512，central-area、Folders 高 144，工作区高 800。副屏两列宽 461，高 764，左列中缝 8。四边单轴缩放，四角双轴缩放。WORK-AREA 五种排序直接放在一级菜单。

Release 0 警告、0 错误。110 项非 UI 检查通过，含双屏窗口测试共 150 项通过，日志见 artifacts/ui-103.log。已核对 6 个区域的缩放控件和边界计算，未实际拖动用户窗口。发布版 check.ps1 自检通过。已正常退出旧版并启动 1.0.3，34 项文件引用、原区域 ID、模式、排序、开机启动、去重和 32 个桌面项目的布局摘要均保留。

## 1.0.2 原坐标显示（已部署）

备份已有布局至本机配置目录。Windows 11 实际 Explorer 对 IShellFolderView 查询返回 E_NOINTERFACE (80004002)。[微软说明](https://learn.microsoft.com/windows/win32/api/shlobj_core/nn-shlobj_core-ishellfolderview) 标明该旧接口从 Windows 7 起不可用。改用 IFolderView 读取图标、客户区位置和网格，在每屏透明区域仅绘制未分组项目。已移除独立未归类窗口和托盘入口，不向系统写入图标位置。

- 运行 scripts/build.ps1 -Publish -OutputPath artifacts/stage102，Release 编译 0 警告、0 错误，102 项测试通过。桌面会话另执行 --ui 共 135 项通过（artifacts/ui-102.log），含隔离文件移出分组、实际 WPF 坐标、透明空白、菜单与显示器布局隔离。发布版 check.ps1 通过。
- 旧版正常退出后原生图标恢复，新版在同一路径启动并沿用当前用户登录项。旧版运行、退出、新版运行三次 --probe 返回的 32 个项目路径及坐标组合摘要一致，布局和 34 个引用与备份一致。原配置在 %LOCALAPPDATA%\DeskIsle\layout.before-1.0.2-20261230-182741.json。当前桌面 32 项均已分组，无需绘制散放图标。
- 未用真实用户文件测试拖放和鼠标框选。仍需检查多 DPI、热插拔和特殊对象。文件操作见 DesktopSurface.cs，DesktopMap.cs 负责只读采集。原位显示模式保持之前的整组接管授权，鼠标框选仅在有散放项目时处理桌面空白处的拖动，不记录鼠标数据。

## 1.0.1 已部署

已确认 1.0.0 正在预览模式，用户明确选择记住去重并在登录后启动。保留 6 个区域与现有引用。已增加工作区文件操作和类型排序，统一双击打开并固定图标行基线。原文件仅在用户明确执行重命名、删除或在资源管理器粘贴剪切内容时发生变化。首次 1.0.1 双屏回归含 --recycle 共通过 130 项。回收站实测只使用专门创建的临时文件，剪切、复制使用合成的数据对象，未覆盖真实剪贴板。

- `pwsh -NoProfile -File scripts/build.ps1 -Publish -OutputPath artifacts/stage101` 通过 102 项测试，Release 0 警告、0 错误。发布版 `--check` 通过。最终 `dotnet tests/bin/Release/net10.0-windows/DeskIsle.Tests.dll --ui` 实际通过 129 项，日志为 artifacts/ui-101-final.log。首次增测的 Windows 回收站操作只执行了一次，见 artifacts/ui-101.log。截图为 artifacts/qa/control-aligned.png 和 artifacts/qa/work-hover.png。
- 旧版退出前在本机配置目录备份 layout.before-1.0.1-20261230-170441.json。一次性使用 Windows Restart Manager 请求旧程序正常退出，未强制结束 Explorer。新版从 artifacts/win-x64/DeskIsle.exe 运行，可通过托盘或 `--exit` 正常退出。配置保存 Deduplicate，当前用户 Run 启动项使用带引号的 EXE 完整路径和 `--startup` 参数。新版已增加启动与 Explorer 重启时的有限重试和手动重试入口。新用户仍须主动选择去重。
- 经用户确认，真实 Windows 11 桌面从显示状态切换为隐藏，原生列表不可见。正常退出后 Shell hidden=False、view visible=True 且无残留恢复记录。再次用已注册的登录命令启动后 hidden=True、view visible=False。主程序与恢复守护进程均在运行。通过 JSON 比对确认 6 区域布局和 34 条引用与升级前一致。未实际注销或重启。
- WORK-AREA 使用 [Shell 剪贴板格式](https://learn.microsoft.com/windows/win32/shell/clipboard) 和 [IFileOperation 回收标志](https://learn.microsoft.com/windows/win32/api/shobjidl_core/nf-shobjidl_core-ifileoperation-setoperationflags)。Ctrl+V 只添加引用，在资源管理器中粘贴才实际复制或移动。回收前检查目标身份，拒绝永久删除请求。仍待人工确认 Explorer 交互式粘贴和实际双击手势。

需求基线见 [DeskIsle-Codex.md](DeskIsle-Codex.md)。工作区初始为空，原文从用户下载目录复制。系统 Windows 10.0.26300 x64，使用工作区内经微软清单 SHA-512 校验的 .NET SDK 10.0.405、WPF、Win32 和 Shell COM。不需要管理员权限或常驻服务。

## 1.0.0 实施记录

1. 已实现文件身份、原位分组、双屏坐标、桌面显示记录与守护进程。Release 测试通过 20 项，覆盖实际临时文件、同名替换、改名、备份、模拟桌面标志、负坐标和热插拔计算。沙箱 COM 首次被拒，普通会话只读验证成功。主屏工作区 2560×1392，副屏 1920×1032，均为 100%，Explorer 标志为显示。未改真实图标设置。
2. 已实现通用窗口、托盘、悬停状态机、拖动缩放、布局保存、显示变更通知和文件事件去抖。修正 C# 查询关键字命名冲突。Release 编译通过，累计 68 项测试通过（含六个区域的 80/180 ms、钉住、手动关闭与编辑保护）。需在成品窗口继续验证真实鼠标。
3. 已实现系统文件图标和缩略图、三类文件区域、拖放、排序、目录链接、失效提示和未归类访问。Release 累计 74 项通过，包括系统图标提取、脚本不执行、批量归属及持久化。修正 partial 参数名称警告。
4. 已实现本地日程、待办和剪贴板。Release 累计 88 项通过。日程用带偏移量的时间和半开区间，待办附件使用文件身份。剪贴板采用 [Windows 排除标记](https://learn.microsoft.com/windows/win32/dataxchg/clipboard-formats)，默认关闭，历史只在内存。使用合成文本、图片和隔离文件测试，未读取私人剪贴板。
5. 已完成 WPF 双屏测试，累计 112 项通过。以独立 ExplorerBrowser 浏览隔离目录，检查无 FWF_DESKTOP，再调用真实 IFolderView2，标志从 40200001 变为 40201001 并恢复。真实桌面仅只读。另用独立进程退出验证守护逻辑，恢复目标是隔离状态。首次打包修正 PowerShell 对 -p: 的参数解析后成功，独立 EXE 的 --check 通过。中文说明和验收清单已随包提供。

## 桌面集成决策

[IFolderView2](https://learn.microsoft.com/windows/win32/api/shobjidl_core/nn-shobjidl_core-ifolderview2) 提供视图级 [FWF_NOICONS](https://learn.microsoft.com/windows/win32/api/shobjidl_core/ne-shobjidl_core-folderflags) 标志。未发现能安全逐条隐藏 Explorer 桌面项目的公开接口。预览模式保留 Explorer。接管仅由用户显式开启，以独立未分组视图提供访问，失败则回退。禁止移动、隐藏或改写原文件，禁止注入和终止 Explorer。

## 2026-12-30 发布核对

- 发布版本为 1.0.0，Windows x64 自包含单文件，未签名。SDK 位于本机工作区 .sdk，源码 ZIP 不带 SDK。运行时 10.0.16，运行时许可随发布包分发。
- `pwsh -NoProfile -File scripts/build.ps1 -Publish` 成功。Release 编译 0 警告、0 错误。非 UI 测试 90 项通过。沙箱内只读 Shell 探测报告 0x80070005，桌面会话另行成功验证。构建日志位于工作区 artifacts/build.log。
- `dotnet tests/bin/Release/net10.0-windows/DeskIsle.Tests.dll --ui` 在普通桌面会话中通过 112 项（含前述 90 项）。工作区 artifacts/ui-test.log 记录通过情况与坐标，artifacts/qa 包含仅由应用自身窗口渲染的测试 PNG。没有截取用户桌面。
- `artifacts/DeskIsle-1.0.0-win-x64.zip` 已解压，包内 EXE 与构建产物的 SHA-256 一致。从解压目录执行 `pwsh -NoProfile -File artifacts/qa/release/check.ps1`，退出码为 0。脚本运行真实发布版的 --check，使用临时空桌面，不写真实 Shell 或剪贴板。
- `pwsh -NoProfile -File scripts/source.ps1` 生成源码包。可用 [README.md](README.md) 的命令重新构建。

## 后续接手

1. 在可恢复 Windows 测试账户继续 [ACCEPTANCE.md](ACCEPTANCE.md) 中的异常退出、初始图标已隐藏和实际注销后登录场景。普通退出恢复与正常启用已完成实机验证。若系统标志与实际列表可见性冲突，则拒绝接管。
2. 核对 Win+D、Explorer 重启、任务栏与全屏层级、原生鼠标和触屏、不同缩放、物理热插拔及主副屏切换。当前对负坐标、缩放和重接使用坐标计算测试，硬件实测仅覆盖双屏 100%。
3. 在没有私人内容的会话测试系统剪贴板监听、回写及暂停。当前对历史和排除逻辑使用合成数据。图片只支持常见 24/32 位 DIB，快速连续复制可能合并。文件移出监视范围时保留失效引用，重新添加后才能恢复。桌面图标的右键菜单仅提供常用操作。
4. 代码入口为 src/Program.cs。Desktop.cs 管理 Shell、状态记录和守护，Model.cs 保存数据，Layout.cs 处理坐标，Frame.cs 与 Hover.cs 控制交互，Isle.cs 负责托盘与生命周期，Modules.cs 协调文件事件。六类 UI 在 Files.cs、Calendar.cs、Todo.cs 和 ClipboardPanel.cs。测试全部在 tests。
