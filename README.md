# GameHelper

GameHelper 是一个面向 Windows 玩家的游戏启动器与桌面助手。WPF 游戏库提供浏览、启动、设置编辑和 Steam 扫描导入；ConsoleHost 统一负责进程监控、游戏时长与 HDR / 倍速自动化，并保留 CLI。当前界面与架构以本次 WPF 设计为准，旧 WinUI 方案已废弃。

`README.md` 的职责是：
- 指导用户如何安装、运行和使用项目。
- 给开发者提供最短路径的本地启动与验证步骤。
- 指向更详细的设计和规范文档，而不是重复它们。

详细设计与规范见 `docs/index.md`。

每次功能或修复交付都会更新本机发布目录并在后台重启监控，检查运行权限、ETW 和游戏库通信。WPF 是日常入口；ConsoleHost 保留后台监控与显式 CLI，不带参数启动会打开 WPF 游戏库。部署步骤见[验证与部署工作流](docs/guides/verify-and-deploy-workflow.md)。

游戏库按 A / Studio 原型还原顶栏、横版 hero、海报网格与紧凑详情，使用原始 SVG 生成一致的 G / 播放标记，右侧详情滚动吸顶，本周时长与趋势图自适应分栏，导航采用统一圆角线条图标；海报固定为 164×246 DIP（2:3），窗口变宽时增加每行列数而不放大海报，末行不拉伸；海报下仅展示时长，打开或返回游戏库、切换类型时默认隐藏本地未找到的游戏；保留明暗主题、实时计时及原有启动设置。侧栏支持 Steam 游戏类型多重归属、未分类和手动修正（自动更新不覆盖）；完整启动配置、海报及类型管理进入二级面板；游玩档案提供总览、趋势、含私人归档的排行、日历与游戏／日期游玩节奏汇总，默认汇总不加载逐次流水，按需打开会话回顾补评。详见[游戏库](docs/guides/game-library.md)与[游玩档案](docs/guides/playtime-dashboard.md)。

## 快速开始

### 环境要求
- 项目仅支持 Windows，开发、测试和 CI 均以 Windows 为准；不提供 Linux/macOS 兼容性支持。
- Windows 10 (19041+) / Windows 11
- .NET 8 SDK（当前仓库通过 `global.json` 锁定 `8.0.417`，允许 `latestPatch` 滚动）
- 使用 Cheat Engine 变速时需本机安装 Cheat Engine（仅离线单机游戏）

### 启动窗口与焦点

开机自启通过 `desktop/GameHelper.Desktop.exe --background` 无窗口启动监控，不创建控制台。主动打开游戏库才正常显示 WPF；部署只在原本打开游戏库时恢复窗口，并使用不激活方式。旧 Console / Launcher 桌面入口迁到游戏库；手动 CLI 仍可使用。详见[启动与后台运行](docs/guides/startup.md)。

后台托盘使用清晰的淡紫底白色 G 图标，按任务栏真实缩放从内嵌多尺寸资源选图，避免小图放大；缩放变化后重新加载，任务栏重建后自动恢复。双击打开游戏库、右键使用快捷菜单；图标仍遵循 Windows 通知区显示偏好。

托盘刷新失败会静默恢复注册并定期重试，不再反复弹出“操作失败”通知；用户主动执行的菜单操作失败仍会提示。

### WPF 游戏库

桌面库支持最小 960×650 窗口；详情正文独立滚动，启动操作固定可达，搜索与筛选空态提供恢复入口。桌面与主机模式共享清晰的操作层级，深浅主题覆盖下拉框和日期弹层；评分窗提供想法说明、实时字数与处理中反馈。

监控恢复会补齐 ETW 中断期间开始的游戏，并对退出事件和延迟变速核对进程身份。游戏库按历史修订复用统计摘要，兼容投影只刷新发生变化的目标，减少轮询与心跳对完整历史的重复读取；保存设置固定使用操作发起时的游戏与版本。GitHub 同步识别仓库、分支、目录及跨天报告变化，上传工作目录按仓库身份隔离。

界面采用 Studio 典藏布局，以暖白、石墨与淡紫品牌色统一海报、统计图表和极简 Logo；详情栏底部固定启动与保存操作，筛选和网格 / 列表提供明确的选中反馈。侧栏底部可切换浅色 / 深色主题，立即生效并记住选择；浅色采用暖白与淡紫，游戏库、游玩档案和弹窗同步适配。

侧栏 **全局设置** 提供开机自启、监控方式、按显示器 HDR 勾选、休息提醒、DDC 两步只读录制、CE 路径及 GitHub 同步状态／测试连接／立即推送；保存后重载自动化，监控方式需重启后台。游戏卡片选中描边保持四角完整，运行中的海报带连续旋转的渐变流光描边与柔和呼吸光晕，退出运行态后停止动画；深浅色和列表视图同步适配。详见[全局设置](docs/guides/game-library.md#全局设置)。

每款游戏可配置按顺序执行的“启动前 / 退出后”程序动作，支持运行（可选等待，最多 30 秒）或按完整路径关闭。启动前失败中止启动；最后一个进程退出后投递到后台串行执行退出动作，失败只记警告；停止时取消未开始动作，已进入动作最多等待 5 秒后继续清理。游戏详情动作区另提供“DS4Windows（PS 手柄）”预设：先启动指定的手柄兼容程序，已运行则复用，再启动游戏。未勾选时会关闭已运行的 DS4Windows；勾选后可自选路径，支持 Steam 入口，游戏退出后保持 DS4Windows 运行。外部启动的受监控游戏也应用该开关。详见[游戏库说明](docs/guides/game-library.md#ps-手柄兼容启动前运行-ds4windows)。

GameHelper 通过查询进程映像路径复用已运行的 DS4Windows，避免因读取进程模块被拒绝而中止游戏启动。

部署后打开桌面的 **GameHelper 游戏库**，或运行发布目录下的 `desktop/GameHelper.Desktop.exe`。支持网格 / 列表、搜索、历史时长、设置保存、添加程序和选择导入 Steam 游戏。启动前确认 HDR，再通过配置的程序、快捷方式或 Steam 入口启动；退出后恢复本工具修改的 HDR。HDR 切换仅支持库内启动；外部启动的游戏（库中显示“运行中·外部”）照常计时、应用倍速并启动或复用配套软件，HDR 勾选降级为显示器游戏模式（遵循预设开关与日照规则），不支持运行中补切 HDR。运行中的游戏卡片（含外部启动）优先排列，并逐秒显示本局已玩时长；系统睡眠 / 休眠期间计时自动暂停，不计入游玩时间。启动失败、两分钟内未识别到进程都会清理，计时只从真实进程开始。未保存的界面草稿单独保留，启动时先保存；保存冲突会在启动按钮旁提示，可仅重新载入当前游戏设置；关闭游戏库继续监控。双击海报与“启动游戏”按钮走同一命令，启动请求成功后游戏库最小化并把前台让给游戏。详见[游戏库使用说明](docs/guides/game-library.md)。

游戏库按已确认的 Steam App ID 缓存官方横竖海报。“按名称补全海报”会查找缺竖图或横图的游戏，清理文件名式标点和版本尾巴后合并国区中文、美区英文搜索结果，并排除已确认的 DLC、原声带等附加内容。也可在单款匹配入口粘贴商店链接或 App ID。Steam 没有可靠结果时会再查任天堂欧洲站，名称完全一致才自动采用，并保存为本地封面。其他没有 Steam 商店页的游戏可分别在数据目录放 `covers\<dataKey>.jpg`（竖图）和 `covers\<dataKey>.banner.jpg`（横图），详见[游戏库说明](docs/guides/game-library.md#steam-海报)。匹配只影响海报，不重命名游戏或改动启动与自动化设置。

侧栏 **游玩档案** 提供 7 / 30 / 90 天及全部历史统计：总时长、会话数、活跃日期、游戏数、日 / 月趋势和游戏排行。游戏库详情与档案排行可编辑私人手帐：在玩 / 已通关 / 全成就 / 搁置 可多选（未开始为默认空状态）、可选通关日期和单行 500 字短评；排行支持状态筛选，手帐仅在本机 Desktop 侧保存、不随 sync 上传。顶部年度游玩日历独立于时间筛选，始终展示最近一年；点击日期查看当日汇总，排行可按游戏筛选汇总。游戏库使用 2:3 竖版海报，海报与档案区域的纵向滚轮统一滚动整页。统计按会话结束日归档，使用已落盘的分钟数，包含已移出游戏库的历史，不计正在游玩的时间。详见[统计页面说明](docs/guides/playtime-dashboard.md)。

**本局打分**：正常退出且保存时长至少 10 分钟的一局会收到一次托盘邀请，点击打开小窗。横排五颗星从左到右为 1–5 星，点击只选择星级，窗口保持打开，可继续写最多 2000 个 UTF-16 字符的想法，点击「保存」后一起提交并关闭；不写想法也可保存。主机模式同样先选星、可填写想法，再「提交评分」，手柄左右选择、确认提交。未提交前关闭或跳过不保存；失败保留输入，保存中防止重复提交。任意已结束会话均可在游玩档案「会话回顾与补评」补评、改分或清除，游戏详情可回顾评分曲线与想法。年度／季度报告及 Markdown 显示不加权平均分、样本数与最高分的一局；想法仅本机展示，不进入 sync 或大模型请求。

**扫描目录** 按游戏目录分组展示程序与推荐依据，默认不勾选；菜单记住最近扫过的目录可一键重扫，结果默认只显示新游戏目录，已在库和手动忽略的目录收起；辅助程序默认收起，可展开手选，每个目录最多选择一个程序，确认后批量添加，并在后台自动匹配 Steam 海报，新增游戏默认关闭 HDR 和倍速；默认游戏库只显示本机已安装，未找到和安装位置待确认的条目单独分组，历史始终保留。各分组内正在运行、最近游玩或最近添加的游戏优先；后台刷新保留菜单和列表状态。**按名称补全海报** 支持中英文名称定向搜索、预览选择和高置信度最佳匹配自动关联（排除 DLC / 画集等），也可关闭自动采用。详见[游戏库使用说明](docs/guides/game-library.md)。新版应用和快捷方式使用统一的 GameHelper [极简 G 轨道图标](docs/design/branding.md)。

开发时可运行 `dotnet run --project GameHelper.Desktop` 连接正在运行的 ConsoleHost。发布版本找不到运行实例时，会在后台启动同一发布目录的监控运行时。旧体验原型保存在 `codex/wpf-library-prototype` 分支。

### 常用 CLI 命令

```powershell
# 打开游戏库（默认）
dotnet run --project .\GameHelper.ConsoleHost --

# 启动监控
dotnet run --project .\GameHelper.ConsoleHost -- monitor [--monitor-type ETW|WMI] [--debug]

# 查看统计
dotnet run --project .\GameHelper.ConsoleHost -- stats [--game <name>]

# 配置游戏
dotnet run --project .\GameHelper.ConsoleHost -- config list
dotnet run --project .\GameHelper.ConsoleHost -- config add <exe|path-to-exe>
dotnet run --project .\GameHelper.ConsoleHost -- config import-steam
dotnet run --project .\GameHelper.ConsoleHost -- config remove <dataKey>

# 统计推送到 GitHub 仓库（自动/手动）
dotnet run --project .\GameHelper.ConsoleHost -- sync now [--force]
dotnet run --project .\GameHelper.ConsoleHost -- sync test
dotnet run --project .\GameHelper.ConsoleHost -- sync status
```

`config.yml` 保持原有键名、字段顺序、列表缩进与写回格式（保存仍会去掉注释和未知字段）；设置保存仅校验全局设置，普通配置变更保持原有拒绝范围；`validate-config` 检查完整文件，YAML 适配层处理格式与兼容读写。

`config list` 会同时显示 `dataKey` 和 `displayName`，方便核对配置显示名。

`config import-steam` 会扫描本机 Steam 的所有游戏库，并批量添加已安装且可定位到主可执行文件的游戏。

更多 CLI 说明见 `docs/guides/cli.md`。

ETW 会话意外中断时会自动尝试恢复，并核对已观察到的游戏进程，补结算中断期间退出的游戏，避免影响下一局计时。准确退出时间无法追回时按核对时刻结算并记录警告；连续恢复失败会明确报错。详见 [ETW 恢复行为与限制](docs/guides/etw-recovery.md)。

### 统计推送到 GitHub（已支持）

把游戏时长统计自动推送到你指定的 GitHub 仓库（公开展示或私有备份）：

- 推送内容为聚合报告（Markdown）+ 按日×按游戏聚合 CSV，只写入仓库的 `game-stats/` 子目录，不含精确作息时间；原始明细可选附带。
- 两种上传方式：`method: git`（默认，复用本机 git 凭据，零 token）或 `method: api`（GitHub token）。
- 自动推送默认每天最多一次，会话结束后不立即上传；也可用 `sync now` 手动触发。
- 配置方法、token 创建与隐私说明见 `docs/guides/sync.md`。

### 运行中拖拽添加（已支持）
- 支持拖拽 `.exe` / `.lnk` / `.url`。
- 当 CLI 主进程已在运行时，新的拖拽启动请求会自动转发给主进程处理。
- 转发请求始终写入运行中主进程当前使用的配置；新启动进程不会通过 IPC 切换主进程的 `--config`。
- 配置会立即热重载，对后续新启动的进程生效。
- 不会破坏“单实例”约束（主进程始终只有一个）。

## 发布

### 发布 CLI

```powershell
# 自包含（目标机器无需预装 .NET Runtime）
dotnet publish .\GameHelper.ConsoleHost\GameHelper.ConsoleHost.csproj -c Release -r win-x64 --self-contained true

# 非自包含（目标机器需安装 .NET 8 Runtime）
dotnet publish .\GameHelper.ConsoleHost\GameHelper.ConsoleHost.csproj -c Release -r win-x64 --self-contained false
```

默认输出目录：
`GameHelper.ConsoleHost\bin\Release\net8.0-windows\win-x64\publish`

发布后 smoke 验证：

```powershell
.\scripts\publish-console-smoke.ps1
```

该脚本会发布 ConsoleHost，并用临时 YAML 配置运行发布目录中的 `validate-config` 和 `config list`，用于提前发现发布产物缺文件、嵌入资源异常或配置解析失败。

## 配置文件

### 配置热重载

在监控运行期间直接编辑 `%AppData%\GameHelper\config.yml`（文本编辑器保存即可），约 0.5 秒内自动生效，无需重启 GameHelper：

- 新增 / 修改 / 删除游戏条目、`enabled`、`hdr`、`speed`、`speedAttach`、`breakReminder`、`monitorMode` 与全局 `hdr` 显示器规则都会自动重载；游戏匹配与变速对之后新启动的进程生效，显示器规则立即重新评估。
- 拖拽添加与 CLI 目录命令修改配置依旧立即重载，与文件监听路径互不冲突。
- 以下项仍需重启进程才会生效：`monitor`（监控器类型，启动时创建）、`sync` 后台推送参数（循环启动时读取）。
- 编辑器保存时文件会短暂处于“被替换/缺失”状态，监听器会跳过该窗口，不会把空配置读进运行中的服务；删除 `config.yml` 也不会清空当前监控状态。
- `validate-config`、`stats` 等一次性命令不会修改系统开机启动项；使用 `GAMEHELPER_DATA_DIR` 的隔离实例也不会修改该启动项。
- 监听失败时只降级热重载（日志有提示），监控本身不受影响。

后台托盘支持查看当前游戏与本局时长、切换主显示器 HDR、临时暂停／恢复休息提醒，以及一键启动最近 5 款游戏。HDR 租约期间禁用手动切换，最近游戏复用游戏库启动流程。详见[托盘快捷操作](docs/guides/startup.md#托盘快捷操作)。

### 连续游戏休息提醒

在全局设置启用休息提醒（或设置 `breakReminder: { enabled: true }`）。累计前台游戏 40 分钟提醒休息，之后每 10 分钟再提醒；跨游戏累计，连续离开游戏满 5 分钟清零。启用后默认在游戏所在屏幕显示短暂浮层，并可播放独立提示音。独占全屏可能只能听到提示音，也可以在设置中改用 Windows 系统通知。详情见[休息提醒指南](docs/guides/break-reminder.md)。

### 显示器预设自动切换（游戏/护眼）

显示器预设自动化默认关闭，需要在全局设置选择具体设备并绑定独立配方，再开启 `monitorMode`。戴尔配方只对绑定的戴尔生效，未配置的电视或显示器不执行预设；旧全局配方保留待绑定，升级时不会自动绑定当前屏幕。有可靠硬件身份时可跨接口识别，否则仅匹配已保存设备路径；离线或身份不明确时暂停。白天打游戏切游戏模式，空闲或日落后切舒适模式，日照支持固定时段、经纬度及 Windows 自动定位。HDR 暂停按目标设备判断，电视 HDR 不影响另一台绑定的 SDR 显示器。详见[显示器预设切换指南](docs/guides/monitor-mode.md)。

U2720QM 默认护眼配方改为单笔 `F0=0x0C`，固件联动完成 `DC=00 / E2=1D / F0=0C`，从游戏模式直接进入护眼；自定义配方仍按原顺序写入。`SetVCPFeature` 每次只写一个码，没有多码原子事务。

每 10 秒查询 Windows 当前 HDR 状态：HDR 开启或状态无法确认时，暂停 DDC 探测与读写；确认关闭后自动恢复当前游戏/日照规则，也能识别手动切换 HDR。与 HDR 也互斥：库内启动且勾选了"启动前开启 HDR"的游戏默认暂停预设切换；若显示器被全局 HDR 规则排除、没有 HDR 租约且确认系统 SDR，则降级使用 DDC 游戏预设（仍遵循日照规则）；外部启动按游戏模式规则处理，不因 HDR 勾选而暂停。SDR 下继续检查显示器连接，连接提示仅在启动、断开或恢复时输出。

### 按显示器选择自动 HDR

在 `config.yml` 配置全局 `hdr: { disabledDisplays: ["DELL U2720QM"] }` 可排除桌面显示器；或用 `hdr: { allowedDisplays: ["Living Room TV"] }` 仅允许电视。两列表可同时配置，排除优先；按完整显示器名或设备路径匹配，忽略大小写，不支持通配符。未配置或两列表均空时保持原行为，配置可热重载。

仅连接被排除的显示器时，库内启动勾选 HDR 的游戏会跳过 HDR，并在确认 SDR 且无 HDR 租约时降级应用 DDC 游戏预设；接允许且支持 HDR 的电视时正常开启 HDR 并暂停 DDC。查询失败、允许设备不可用且非规则排除，或开启未确认时仍拒绝启动。规则不会关闭用户原本开启的 HDR。完整示例见[游戏库指南](docs/guides/game-library.md#hdr-和启动失败)。

### 更新重启不断计时（会话跨重启续算）

GameHelper 更新替换重启（或异常崩溃）时，正在统计的游戏会话按**原开始时间**续算，游戏退出时落一条连续记录；游戏在停机间隙退出的，按最后已知存活时间收尾落库。SQLite 在途事务记录全部游戏进程，并在兼容期输出 `%AppData%\GameHelper\inflight-sessions.json`，随每次进程变化及每 10 秒刷新；恢复后立即原子重写，连续多次更新也能接续。进程创建时间用于防止同一程序复用 PID 时串局，恢复落库失败则保留快照重试。部署脚本 `-Restart` 只清理已退出属主的 ETW 会话，且新实例启动失败会恢复旧产物和旧实例。详见[验证与部署工作流](docs/guides/verify-and-deploy-workflow.md)。

默认路径：`%AppData%\GameHelper\config.yml`

示例：

```yaml
monitor: ETW
startup:
  launchOnStartup: false
cheatEngine:
  executable: "C:\\Program Files\\Cheat Engine\\cheatengine-x86_64-SSE4-AVX2.exe"
games:
  - dataKey: witcher3
    executable: "D:\\Games\\The Witcher 3\\bin\\x64\\witcher3.exe"
    displayName: 巫师3
    enabled: true
    hdr: false
    speed: 2.0
    # 可选；默认 auto（检测到 mod loader 时延迟附加速度）
    # speedAttach: immediate
```

说明：
- `dataKey`：统计主键，写入 `playtime.csv` 的 `game` 字段，必须全局唯一。
- `executable`：可执行文件路径或进程文件名；路径会用于精确匹配，文件名会自动从路径派生。
- `enabled`：是否参与监控、时长统计和自动化。
- `hdr`：是否在该游戏运行时由 GameHelper 自动开启 HDR；`false` 不会关闭用户已经手动开启的 HDR。
- `monitorModeEnabled`：是否让该游戏参与显示器预设自动切换。默认参与，设为 `false` 可单独关闭；只对全局已启用、已绑定且支持 DDC/CI 的 SDR 显示器生效。桌面“设置与管理…”和主机模式“当前游戏设置”均可修改。详见[显示器预设](docs/guides/monitor-mode.md)。
- `speed`：可选的游戏倍速，必须大于 `0`；省略时不修改速度。GameHelper 为每次附加动态生成独立的临时 CE 表，同一 PID 的多次请求互不覆盖，无需维护 `.CT`。
- 桌面主倍速滑块保留 0.1–10×，拉宽常用的 1–2× 区间，方向键可按 0.1× 微调。
- `speedHotkeys`：可选的游戏内多档快捷键列表；每项 `hotkey: Ctrl+F1` 搭配 `speed: 2` 直达档位、`speed: 1` 一键原速，省略该项 `speed` 在主倍速与原速间切换。WPF 游戏设置可逐行编辑（例如 `Ctrl+F1=2`、`Ctrl+F2=1`、`Ctrl+F3=toggle`），草稿保留未完成文本；保存后下次游戏启动生效。
- 游戏退出后，为它启动的 CE 倍速实例会自动关闭；手动打开的其他 CE 不受影响。手动把该实例切换到其他进程时，取消自动关闭。
- `speedAttach`：可选的 CE 附加时序策略，`auto`（默认）在检测到 BepInEx/MelonLoader 时推迟附加到 loader 启动完成之后（90 秒超时兜底），`immediate` 恢复一启动就附加的旧行为。
- `cheatEngine.executable`：Cheat Engine 可执行文件的绝对路径；只在至少一款游戏配置了 `speed` 时使用。
- `cheatEngine.speedHotkeys`：可选的全局默认倍速热键，格式同游戏的 `speedHotkeys`；配置了 `speed` 但没填自己热键的游戏自动使用，游戏自己的列表整体替换默认。WPF「全局设置 → Cheat Engine」可逐行编辑。
- `startup.launchOnStartup`：是否随系统启动 GameHelper。
- `sync`：统计推送到 GitHub 的配置（省略整段表示未配置；完整字段见 `docs/guides/sync.md`）。

ETW 启动后会补扫已经运行的配置内游戏，因此先开游戏、再开 GameHelper 也会应用倍速并开始计时；没有恢复快照时从接管时刻计时，已有快照则保留原起点。

Unity 游戏重复附加时会重新连接已有 CE 钩子并刷新实际速度，保留暂停状态，避免配置 1.5 倍在重启后只改目标变量或重复相乘。

首次使用倍速前，需要在 Cheat Engine 的设置中允许受信任表执行 Lua；否则 CE 会在每次加载 GameHelper 生成的表时询问。完整说明与注意事项见 [游戏倍速配置](docs/guides/game-speed.md)。该功能只适合离线单机游戏，不要用于联网或带反作弊的游戏。

游玩中重启 GameHelper 会保留同一游戏已有的 GameHelper 倍速窗口和当前档位，不重复打开 Cheat Engine。

CLI `config add` 可接收可执行文件名或 `.exe` 路径。传入路径时会保存到 `executable`，运行时从中派生路径与候选进程名。

配置更新以完整文档事务提交：修改游戏清单不会覆盖监控或启动设置，写入失败也不会留下部分更新。

监控匹配：
- GameHelper 只处理启用配置中的候选进程名，候选名来自 `executable` 的文件名；ETW 与 WMI 降级路径都使用这道候选名门控。
- 完整路径只在候选进程需要路径消歧时解析；非候选进程不会触发路径查询、WMI 详情查询、ProductName 读取或模糊匹配。

## 项目结构
- `GameHelper.ConsoleHost`：CLI 入口
- `GameHelper.Core`：核心模型与业务逻辑
- `GameHelper.Infrastructure`：平台集成与持久化
- `GameHelper.Tests`：单元/集成测试
- `docs`：活文档、计划与归档材料

## 开发与验证

```powershell
dotnet build GameHelper.sln
dotnet test GameHelper.sln
.\scripts\publish-console-smoke.ps1
```

Windows CI 构建整个解决方案，并自动验证隔离后台实例的无控制台启动、沙盒写入、ETW 与游戏库 IPC；硬件与真实部署仍按[实机验证流程](docs/guides/verify-and-deploy-workflow.md)验收。

更完整的架构、规范和计划见：
- `docs/architecture/index.md`
- `docs/prd/index.md`
- `docs/plans/index.md`

## 许可
- 开源使用：AGPL-3.0
- 商业使用：见 `LICENSE`

自动监控、更新及默认回归使用后台入口；CE 与 DS4Windows 请求隐藏启动。测试游戏采用无窗口探针，避免回归时弹出命令行。

游玩档案内可生成年度／自然季度报告，查看 Top 5、月周分布、本期通关与上期对比并导出 Markdown；本期通关读取本机手帐的已通关／全成就记录。可选配置 OpenAI 兼容接口生成点评，默认关闭。详见[游玩报告指南](docs/guides/playtime-report.md)。

SQLite 存储内核与[导入／兼容工具](docs/architecture/sqlite-import-tools.md)支撑会话切库和离线降级；六类 Desktop 侧数据已按配置 scope 迁入同一 SQLite；评分行为按 ADR-0004 后续批次接入。

会话历史与在途恢复首次启动校验后自动迁入 SQLite，失败保留原件并沿用旧存储；首个发布周期保留完整 CSV/快照投影。普通更新只处理变更或需要补齐的文件，离线降级仍做全量校验，见[会话存储与降级说明](docs/architecture/sqlite-session-storage.md)。

统计、档案、年度／季度报告及 sync 直接从 SQLite 一致历史快照读取，输出格式与旧版相同；sync 按数据库标识与历史修订判断更新，上传期间新增会话留待下次，心跳与 checkpoint 不触发上传。兼容投影故障不影响库读取，未激活时保留旧存储行为。

手帐、手动类型、海报关联、完整草稿、扫描选择和主题首次打开各配置时独立导入 SQLite，共享时长不重复导入；保存冲突或失败保留编辑。报告在后台同一读事务读取历史与该配置的手帐，兼容窗口继续输出六类旧 JSON。数据库尚未激活时保留旧文件路径。详见 [Desktop 数据存储](docs/architecture/sqlite-desktop-storage.md)。

Desktop 启动预读与手帐打开在后台线程读取侧数据；重新载入草稿会保留另一窗口的新编辑，丢弃本窗口草稿仍检查原版本。扫描大列表与长 SQL 同样受短事务预算约束。

每日健康检查和自动本机备份已启用（每日成功版本保留 7 份、升级前保留 3 份）；投影／备份失败有托盘提示，完整性失败停止写入与同步。首个 SQLite 正式版保留一个发布周期的旧格式投影；安全退回旧版必须先停止后台和游戏库，再用新版 `storage prepare-downgrade` 并通过 `storage check-downgrade`，重新升级先执行 `storage reupgrade <manifest>`。恢复与完整步骤见[SQLite 维护与恢复](docs/guides/sqlite-recovery.md)。

### 私人收藏

单款游戏“设置与管理”或主机游戏设置中勾选“私人收藏（默认隐藏）”并保存后，只在“私人收藏”中展示；普通列表、搜索、继续游玩及补海报列表均隐藏，运行中也不例外。首次进入需设置 4–32 位字母或数字密码，之后每次进入（含主机模式）都先验证，离开分类即重新锁定。密码验证和保存不阻塞界面，取消验证后不会被迟到的结果解锁。密码只保存本机加盐哈希，不上传 sync；密码管理窗口支持 Esc 关闭。主机模式可从系统菜单明确进入私人收藏，肩键只循环普通分类。标记独立于 Steam 类型并支持取消，重新打开游戏库默认隐藏；后台计时、自动化、统计和通知保持原有行为。详见[私人收藏](docs/guides/game-library.md#私人收藏--默认隐藏)。

### 游戏手柄支持信息

游戏库后台使用 Steam appdetails 自动读取完整／部分手柄支持及 DualShock、DualSense 声明。AppID 优先来自 `steam://rungameid/`，其次采用已有海报关联，不按名称猜测。海报底部红色“不支持手柄”表示 Steam 有条目但未标注支持，提示文字为“Steam 未标注手柄支持”；无 AppID 或请求失败属于未知，不显示红标。

详情显示来源说明，在游戏设置可手动设为支持／不支持或清除，手动结果优先且按配置与 DataKey 保存。更多筛选支持“只看不支持手柄”。自动结果存于 SQLite，30 天刷新；请求串行间隔至少 1.5 秒，失败指数退避（2 分钟起，最多一天），离线保留缓存。旧“手柄支持”启动预设改名“启动 DS4Windows”，行为与配置字段不变。支持信息独立于输入层，主机模式复用这些标记和筛选。

游戏库支持 Xbox、PS4 / PS5 手柄前台导航与启动：方向键/左摇杆选游戏，A / × 启动，B / ○ 返回；详见[手柄操作](docs/guides/game-library.md#手柄操作)。设备空闲 0.5 秒后可换另一手柄操作；失焦或最小化后仅保留全局模式组合键监听，普通导航不响应；设备接管不重放旧按键，SDL 增强报告设置覆盖进程环境变量。开机仅托盘驻留时，也可按 View/Back + Start（PS4 Share + Options；PS5 Create + Options）唤出主机模式；主机模式在后台时同一组合键恢复到前台，前台时切回桌面库。

托盘手柄监听只读取唤醒组合键。游戏库打开后后台监听停止采样，库退出后恢复；没接手柄时以较低频率发现设备，已连接手柄的采样间隔不变。

游戏库支持全屏主机模式：横向海报、手柄页签、详情与启动，Xbox / PS4 / PS5 输入沿用桌面手柄层。托盘或库顶部进入；游戏库进程运行期间，可全局使用 View/Back + Start（PS：Share/Create + Options）双向切换，按住只切换一次；默认直接进入可在全局设置开启。主机模式固定使用深色高对比配色，海报选中框按卡片内容收拢，不受桌面浅色主题影响。详见 [游戏库主机模式](docs/guides/game-library.md#全屏主机模式)。

主机模式下，L2/R2（Xbox：LT/RT）按当前可见的一屏海报前后翻页，L1/R1（LB/RB）继续切换分类页签。主页或详情按 □（Xbox：X）可直接打开当前游戏的自动化设置；搜索键盘里的退格、评分里的填写想法仍使用原方块键操作。

主机模式选中海报后，按 A / × 即可启动或回到正在运行的游戏。方向键上或左摇杆向上打开详情。部分支持和 Steam 未标注会在海报上提示，只有手动标为不支持手柄的游戏才会要求再次确认。

主机模式按当前操作的手柄显示按键图标：PS4／PS5 使用单色矢量交叉、圆圈、方块、三角及肩键、Options、Share/Create 图标，Xbox 使用对应按键。主页、详情和菜单／设置／搜索／评分弹层保持一致；图标与操作说明成组换行，缩放时保持清晰。

主机模式的所有分类和搜索默认隐藏已确认本地程序不存在的游戏；安装位置待确认的平台入口仍保留，运行中的游戏也保留以便返回。刷新时自动更新列表，不删除游戏配置或历史记录；隐藏条目仍可在桌面库“本地未找到”中查看。

主机界面采用沉浸深色与淡紫选中态，展示所选游戏摘要和渐隐横图背景；海报保持 2:3，小窗口等比缩放。后台刷新时，列表不变就保留海报和选中状态，运行中和评分提示仍照常更新。详情操作固定底部，系统菜单、设置、确认、键盘与评分统一为分层浮层；滚动时操作提示和错误反馈保持可见。详见[主机视觉说明](docs/design/console-mode.md)。

主机模式等待启动期间会保留原请求，禁止重复启动；超时提示保留到返回或重试，运行恢复按运行时确认的请求与进程关联。

主机模式支持手柄系统菜单（退出、HDR、休息提醒、睡眠／重启／关机确认）、回到／结束运行中游戏、本局五星打分，以及名称搜索与屏幕键盘。系统菜单的“当前游戏设置”可编辑自动 HDR、显示器预设切换、启动 DS4Windows、倍速开关和倍率（0.1–10×）；上下选项、左右调整、确认保存，取消不写入。DS4Windows 与倍速在下次启动游戏时应用，显示器预设随配置刷新生效，HDR 沿用后续自动调度。显示器 HDR 临时开关与自动 HDR 配置分开，DS4Windows 路径及 CE 环境仍在桌面设置。

从 GameHelper 启动的游戏退出后，原先的桌面库或主机模式会恢复到前台并取得键盘焦点，方便继续手柄操作；只跟踪本次启动关联的会话，外部启动或无关会话结束不会触发恢复。桌面停留统计页或最小化期间仍会观察退出。

Steam URI／快捷方式未返回 PID 时，主机模式会关联启动前未运行、两分钟内首次出现的同游戏会话，支持自动最小化、退出恢复和本局评分；超时或请求前已运行的会话不关联。运行时在期限内确认的关联不因界面接收延迟失效，主机窗口独立刷新游戏运行状态。

### 存档恢复与修改技能

仓库提供代理技能 [game-save-editing](.agents/skills/game-save-editing/SKILL.md)，可用 `$game-save-editing` 请求定位、恢复或修改指定单机游戏存档。通用流程复用备份和校验，字段与加密参数按游戏版本分析；已收录 Peeping Dorm Manager 的案例。这是代理操作指南，尚未集成到 GameHelper 界面或 CLI。

监控会用 Windows 进程创建身份核对 PID，避免 ETW 时间转换偏差导致游戏仍运行时提前结算、关闭 HDR；补偿退出日志记录具体判定原因，见 [ETW 恢复说明](docs/guides/etw-recovery.md)。

游戏详情支持启动前／退出后自定义程序动作。多个受托管的启动前动作共享一个轻量进程，可避免重复启动，并可在游戏退出时清理本次启动的程序和子进程，适合 BAT／Node 等配套工具。慢启动动作运行期间，其他游戏库窗口仍可读取列表。配置示例见 [游戏库动作指南](docs/guides/game-library.md#启动前--退出后通用动作)。
