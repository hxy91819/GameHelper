---
name: gamehelper-cover-art
description: "给 GameHelper 游戏库手动补充封面（海报）。用户说“补封面”“补海报”“缺封面的都找下”“匹配海报”时使用；有 Steam 页写 AppID 关联，没有就放本地 covers 竖图 + 横图，不删条目、不改启动配置。"
---

# GameHelper 封面补充

给已安装的 GameHelper 游戏库补封面。全程是数据操作，不需要重新编译或部署。两条路径：

- **有 Steam 商店页** → 写 `dataKey → AppID` 关联并下载胶囊图（`poster-tool`）。
- **没有 Steam 商店页**（主机独占、itch.io、自有渠道）→ 不伪造 AppID，把官方图放进 `covers\`，竖图和横图都要放（`local-cover-tool`）。找图的具体渠道与网络可达性见 [references/cover-sourcing.md](references/cover-sourcing.md)。

## 边界

- 只改 `%AppData%\GameHelper` 下的海报数据：`config.yml` 里的游戏清单只读，`config.yml.desktop-artwork.json` 存 `dataKey → AppID`，`cache\steam-posters\<appid>.jpg` 是桌面端优先读取的图片缓存，`covers\<dataKey>.jpg` / `covers\<dataKey>.banner.jpg` 是无 Steam 身份时的本地封面。
- 不删除游戏、不改 `executable` / `launch`、不动历史时长；用户要求合并重复条目时再单独处理。
- 不伪造 AppID。找不到 Steam 商店页（如 古龙风云录、Harem Hotel、JinGu、That New Teacher）就走本地封面，不要硬塞一个近似游戏的 AppID。
- AppID 关联文件只在游戏库窗口创建时读取一次；写完必须关闭并重新打开游戏库窗口才能看到（本地 `covers\` 不同，每次加载都重读，点“刷新”即可）。主机热重载配置与海报无关。
- **SQLite 激活后关联真身在数据库里**：`%AppData%\GameHelper\userdata.db` 存在且 `migration_state` 有 `activated` 行时，桌面端从 `artwork_links` 表读关联，`config.yml.desktop-artwork.json` 只是单向兼容投影。此时 `poster-tool Add` 只写 JSON，会在几十秒内被下一次全量投影（任何桌面保存都会触发 `SqliteLegacyCompatibility.ExportAsync` 重写全部侧文件）按数据库真身覆写掉。先探明模式再动手。

## SQLite 模式写入配方

1. 只读探查用 python `sqlite3`（`file:...?mode=ro`），连接上必须 `create_collation('GH_ORDINAL_IGNORE_CASE', lambda a,b: (a.upper()>b.upper())-(a.upper()<b.upper()))`，否则索引扫描直接报 no such collation。
2. 写入走发布目录里的真实代码路径（自带锁/修订/投影协议），临时 console 项目引用 publish 下的 `GameHelper.Infrastructure.dll`、`GameHelper.Core.dll`、`Microsoft.Data.Sqlite.dll` 及 SQLitePCLRaw 三件套：
   - `store = new SqliteDesktopStore(factory, configPath)`，`baseline = store.Read("artwork")`；
   - 反序列化 `Dictionary<string,uint>` 加上新键后 `store.Save("artwork", baseline, json)`；
   - 再 `await new SqliteLegacyCompatibility(factory, TimeProvider.System).ExportAsync()` 让投影 JSON 同步。
   - 演练时先把真库 `backup()` 到临时目录、跳过 ExportAsync（它会按 config_path 写真实文件）；运行中实例的会话写入会推进 `data_revision`，属正常竞争。
3. 桌面端 `_links` 在进程构造时读取一次，**重开窗口没用**，必须整个 App 重启才生效；乐观修订协议会保护外部写入（旧进程后续保存会报"已被另一窗口修改"而非静默删除）。重启用部署脚本的手法：`Stop-Process -Force` 桌面进程（不碰 ConsoleHost 计时）+ `dot-source scripts/start-checked-instance.ps1` 后 `Start-RestoredDesktop <publish>\desktop\GameHelper.Desktop.exe`（`--restore`：不抢前台、不自动进主机模式）。用户游戏在飞时等会话结束再重启。

## 数据与解析顺序

- 桌面端解析：手动关联 → 启动入口里的 `steam://rungameid/<id>`、`.url`、`steam_appid.txt`、Steam `appmanifest` → `%AppData%\GameHelper\cache\steam-posters\<id>.jpg` → Steam 客户端 `appcache\librarycache` → `covers\<dataKey>`（仅无 Steam 身份时）→ exe 图标。
- 关联文件是 UTF-8。用 Windows PowerShell 5.1 读写时必须显式指定 UTF8，否则中文 `dataKey` 会乱码。

## 流程

1. 盘点缺封面：
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .agents\skills\gamehelper-cover-art\scripts\poster-tool.ps1 -Action List
   ```
2. 搜索候选（中英文各搜一次，见下方“国区漏结果”）：
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .agents\skills\gamehelper-cover-art\scripts\poster-tool.ps1 -Action Search -Term "Being a DIK"
   ```
3. 逐个确认：只取 `type=app` 的本体，排除 Soundtrack、DLC、Artbook、Guide、Bundle。拿不准时用 `-Action Add` 打印的 Store item 名称和 `type=0` 核对。
4. 写入并下载（幂等，可重复执行）：
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .agents\skills\gamehelper-cover-art\scripts\poster-tool.ps1 -Action Add -DataKey beingadik -AppId 1126320
   ```
5. 验证：
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .agents\skills\gamehelper-cover-art\scripts\poster-tool.ps1 -Action Verify
   ```
   目标 `dataKey` 应出现在 List 的有封面列表里；然后关闭并重开游戏库窗口确认显示。

`-ConfigPath <沙盒目录>\config.yml` 可把整套读写指向复制出来的配置做演练，缓存与关联文件都会落在同目录。

## 无 Steam 商店页：本地封面

确认没有 Steam 身份（两轮 Search 都没有 `type=app`，目录里也没有 `steam_appid.txt` / `steam://` 入口）后走这条线，**只写 `covers\`，不碰关联表和数据库**。

```powershell
# 一次写入竖图 + 自动生成横图（IGDB 原图地址的拿法见 references/cover-sourcing.md）
powershell -NoProfile -ExecutionPolicy Bypass -File .agents\skills\gamehelper-cover-art\scripts\local-cover-tool.ps1 -Action Install -DataKey cadence -ImageUrl https://images.igdb.com/igdb/image/upload/t_original/cob88s.jpg
# 只重算横图 / 校验尺寸体积可解码
powershell -NoProfile -ExecutionPolicy Bypass -File .agents\skills\gamehelper-cover-art\scripts\local-cover-tool.ps1 -Action Banner -DataKey cadence
powershell -NoProfile -ExecutionPolicy Bypass -File .agents\skills\gamehelper-cover-art\scripts\local-cover-tool.ps1 -Action Check  -DataKey cadence
```

- **竖图和横图必须都放**：桌面端判定缺海报是 `!ArtworkIsCover || BannerArtwork is null`，只放竖图仍会留在“海报补全”列表里，继续旅程和详情卡顶部也没有图。
- 图源优先级、各站点可达性、banner 合成配方（逐行复制边界像素，接缝差 ≤3 色阶）都写在 [references/cover-sourcing.md](references/cover-sourcing.md)。别用“整图模糊压暗”或“16:9 促销图”凑数。
- 卡片是 2:3 cover 裁剪：3:4 竖图安全（左右各裁约 4%），16:9 只剩中间 37%。宽度 <200 或 >8192、文件 >5 MiB 会被直接丢弃。
- 本地封面每次加载都重新读文件，游戏库点“刷新”即可看到，**不用重启后台或桌面进程**。

## 常见坑

- **国区搜索漏结果**：`l=schinese&cc=CN` 会漏掉成人/未过审游戏（Being a DIK、SEXNATURAL、Yakuza Rogue 等都只在 US 商店返回）。统一先搜 `cc=US&l=english`，再用中文补一遍。
- **原声带陷阱**：极品采花郎的 3929550 是 Soundtrack，本体是 2897760。`Add` 默认拒绝 `type≠0`；只有用户明确要求给非本体配图时才加 `-Force`。
- **灰色占位图**：直接拼 `library_600x900_2x.jpg` 对部分游戏返回纯灰图（如 Battlefield 6）。必须优先用 StoreBrowse `assets` 里的 `library_capsule_2x` 带哈希路径；脚本已按此顺序回退。
- **同名多条**：同一游戏可能在配置里有多条（如 Shambles 的旧目录）；先确认要改的 `dataKey`，不要靠显示名猜。
- **共享工作区**：可能还有别的实例或 worktree 在用同一份 AppData；不要杀进程、不要改 `config.yml`，只写海报关联和缓存。
- **匹配器已升级（2026-10-30）**：桌面“海报补全”对话框的自动最佳匹配已能覆盖版本号文件名（`Orc.Massage.v07.08.2023` → Orc Massage）与结尾别词（`NTRaholic` → NTRaholic Remix）；本技能仍用于 CLI 批量盘点/写入及无商店页的如实报告。别词白名单与规则见 `docs/guides/game-library.md` 的 Steam 海报一节。
- **无商店页走本地封面（2026-12 更新）**：itch.io / 主机独占等无 Steam 页的游戏不写关联、不伪造 AppID——把 `covers\<dataKey>.jpg`（竖图）和 `covers\<dataKey>.banner.jpg`（横图）放齐即自动显示，`poster-tool List` 已把 covers 计入“有封面”。**找图这件事不好找**：搜索引擎、SteamGridDB、GameFAQs、Fandom、各种价格站基本都 403 或不可达，唯一稳定通的是 `images.igdb.com`；完整渠道表与踩坑记录见 [references/cover-sourcing.md](references/cover-sourcing.md)，重查网络前先读它。

## 完成判据

- `Verify` 的 stale 和 missing 为 0（或剩下的都确认没有 Steam 页）；SQLite 模式下用 python 只读查询核对 `artwork_links` 行确实写入。
- 走本地封面的条目要 `local-cover-tool.ps1 -Action Check` 竖图/横图双 PASS。
- 重开后的游戏库窗口能看到新封面（本地封面点“刷新”即可，关联表改动需重启 App）。拿不到图时如实列出剩余条目，不要编 AppID 或用无关素材凑数。
