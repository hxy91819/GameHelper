# 模拟器游戏（同一 exe 承载多款游戏）

模拟器把许多游戏跑在同一个可执行文件里。GameHelper 按进程识别游戏，因此默认只能把这类游玩记在模拟器名下；本页说明用一份 exe 副本让每款游戏各自成立的配置方式。

## 为什么不能按启动目录或参数识别

`GameProcessMatcher` 的匹配顺序是固定的四层，全部基于进程本身：

1. 精确的可执行文件路径（配置的 `executable`）；
2. 由 PID 解析出的可执行文件路径；
3. 精确的可执行文件名，且同名条目必须唯一；
4. 元数据（`ProductName`）模糊比对。

命令行、窗口标题、工作目录都不采集。模拟器从自身目录启动，工作目录也不指向 ROM，所以"在哪个目录启动"不成立；`eden.exe` 无论载入哪款游戏都是同一个路径、同一个名字。同名的多条配置也不会互相回退：`Match` 在候选不唯一时返回未匹配，`GameConfigLookup.Resolve` 同样只在同名条目唯一时才按名字定位 —— 结果是记不上，而不是记到错的游戏。

## 配置方式：一款游戏一份 exe 副本

模拟器不依赖自身文件名，复制一份改名即可。以 Eden / yuzu 为例，便携版的密钥、存档和设置在 exe 同目录的 `user\` 下，副本共用同一份数据，所以切换 exe 不会丢档：

```powershell
cd D:\Games\Eden
Copy-Item eden.exe eden-smbw.exe
```

在游戏库里添加这一份副本，程序与启动入口都指向副本，ROM 路径放进启动参数：

```yaml
games:
  - dataKey: super-mario-bros-wonder
    executable: D:\Games\Eden\eden-smbw.exe
    displayName: 超级马力欧兄弟 惊奇
    enabled: true
    hdr: false
    launch:
      target: D:\Games\Eden\eden-smbw.exe
      arguments: '"D:\Games\Super Mario Bros. Wonder\data\games\SMBW.nsp"'
      workingDirectory: D:\Games\Eden
```

- `arguments` 里的 ROM 路径带空格时必须加引号；这些字符按原样交给 `ProcessStartInfo.Arguments`。
- `workingDirectory` 填模拟器目录，与双击启动的行为一致。
- 保存后运行 `GameHelper.ConsoleHost.exe validate-config` 确认，输出 `Config is valid.` 与条目数量即可。

## 计时归属

- **库内启动**：启动入口就是副本，进程被识别后计入该条目，`launch_source` 记为 `library`。
- **外部启动**（在模拟器里自己点游戏、桌面快捷方式）：副本名字与路径都和配置一致，同样计入该条目，`launch_source` 记为 `external`。实测直接运行副本会得到该 `dataKey` 的快照与落库会话，不需要从游戏库拉起。
- 跨重启的在途会话恢复沿用快照里的 `DataKey`，与启动来源无关。
- HDR、倍速、DS4Windows、休息提醒按同一套匹配结果生效；模拟器通常填 `hdr: false`，SMBW 这类游戏本身没有 HDR 选项。

## 不要这样做

- **不要建一条通用的"Switch 模拟器"条目**：模拟器挂在游戏列表或设置界面时也会被算成游玩时间。
- **不要给同一个 exe 配多条**：候选不唯一时既不匹配也不回退，只会丢记录。想分开就必须复制副本。
- 不需要为了让识别成立而删除原 `eden.exe`；两条条目只要 exe 不同就互不干扰。

## 海报

Switch 游戏没有 Steam 商店页，走本地封面即可，GameHelper 不会覆盖用户手放的文件：

- 竖图 `%AppData%\GameHelper\covers\<dataKey>.jpg`，按 2:3 使用；同时接受 `.jpeg` / `.png`。
- 横图 `%AppData%\GameHelper\covers\<dataKey>.banner.jpg`，宽度不小于高度即视为可用。
- 单个文件上限 5 MiB；`dataKey` 只允许字母、数字、`-`、`_`，因为它同时是文件名。

任天堂欧洲站是内置的补充来源，但它只提供 1:1 方图和 2:1 横图，**没有官方的 2:3 竖版**。方图会由 `PosterComposer` 缩放后居中，上下用同一张图的高斯近似（缩小到 8×12 网格再放大）压暗作背景补成 2:3；手放封面可以完全跳过这一步。

## 升级模拟器

副本是独立文件，升级需要重新复制：

1. 解压新版本到同一目录，覆盖 `eden.exe`；
2. 按新的可执行文件重新生成各副本（`Copy-Item eden.exe eden-<游戏>.exe`）；
3. `validate-config` 复查，路径不需要改动。

旧副本在覆盖前仍可运行，但版本落后于主 exe。

## 已知限制

- 每款游戏多占一份 exe 体积（Eden 约 62 MB），数量取决于同时玩的 Switch 游戏数量。
- 这类条目没有 Steam App ID，类型显示为未分类，手柄支持为未知。
- 若将来需要"同一个 exe 按命令行参数区分"，需要在采集侧增加命令行读取并在匹配器中加一层，属于未实现的能力，不在本页方案内。
