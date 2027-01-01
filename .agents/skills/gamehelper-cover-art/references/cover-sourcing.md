# 无 Steam 商店页游戏的封面来源

给没有 Steam 页（主机独占、itch.io、自有渠道发行）的游戏找竖版海报和横图。**这张表 2026-12 实测过网络可达性，重查之前先按这里的结论走，别再从搜索引擎一路试。**

## 1. 先确认真的没有 Steam 页

```powershell
poster-tool.ps1 -Action Search -Term "<英文名>"   # 先 cc=US&l=english
poster-tool.ps1 -Action Search -Term "<中文名>"   # 再补一遍
```

两轮都没有 `type=app` 才算没有。同时看一眼游戏目录：

- 有 `steam_appid.txt`、`steam://rungameid/<n>` 启动入口、或位于 `steamapps\common\<dir>`（有匹配 `appmanifest_*.acf`）→ 就是 Steam 游戏，走 `poster-tool -Action Add`，不要放本地封面。
- `SteamArtworkIdentity.Parse` 只认纯数字、`steam://rungameid/<n>`、`https://store.steampowered.com/app/<n>` 三种形式。游戏目录里常见的广告 `.url`（`URL=https://www.gamer520.com/...`）不会产生 AppID。
- 一旦有 AppID，本地封面会被自动忽略（代码里 Steam 身份优先）。

## 2. 素材来源（按成功率排序）

### IGDB 原图 —— 首选竖版海报

```
https://images.igdb.com/igdb/image/upload/t_original/<cover_id>.jpg
```

- `images.igdb.com` 直连无风控、无需 key，**这是唯一稳定可用的图源**。
- 尺寸变体：`t_cover_big`=264×374、`t_cover_big_2x`=528×704、`t_original`=上传原图（常见 750×1000，即 3:4；也有 2:3 的）。做海报只用 `t_original`，`t_cover_big*` 只用来快速预览确认是不是这款游戏。
- 拿到图先看一眼：`t_original` 通常是官方主视觉（含标题字），比商店箱绘干净，适合游戏库卡片。

**cover_id 怎么拿**：`backloggd.com` 的游戏页把 IGDB 封面直接嵌在 HTML 里。

```powershell
$slug = '<完整英文标题小写，非字母数字换成 ->'
$html = (New-Object Net.WebClient).DownloadString("https://backloggd.com/games/$slug/")
[regex]::Match($html, 't_cover_big/([a-z0-9]{5,6})').Groups[1].Value
```

- 例：`cadence-of-hyrule-crypt-of-the-necrodancer-featuring-the-legend-of-zelda` → `cob88s`。
- slug 用的是**完整副标题**，不是简称。标题从 Wikipedia 条目名或 Nintendo 商店页 JSON-LD 的 `name` 取。
- backloggd 有 Cloudflare 风控：**搜索接口（`/search`、`/search/games`）几乎必 403**；游戏详情页第一次能拿到，连续几次后同样 403。拿到 id 立刻把图下载下来（`images.igdb.com` 不受影响），别把 backloggd 当稳定 API。

### Nintendo 官方商店 —— 只有 16:9，不能当竖版海报

```powershell
# 页面里的 JSON-LD image 与 assets.nintendo.com/image/upload/... 都是横图
curl "https://www.nintendo.com/us/store/products/<slug>/" | Select-String "assets.nintendo.com/image/upload"
```

- 尺寸 1920×1080 / 1280×720，内容是主视觉或游戏截图。
- **坑**：促销期（如免费试玩）的主视觉会带 `Demo Available` 角标，直接当 banner 很难看。截图类素材也不要当 banner。
- 竖版海报槽是 2:3 cover 裁剪，1920×1080 塞进去只剩中间 37% 宽，标题会被切掉 —— 别用。

### Wikipedia —— 只够占位

`action=query&prop=imageinfo` 或 `Special:FilePath` 能取到，但条目封面通常是 300×300 的 eShop 图标（方形、非箱绘）。除非用户只要"有个图"，否则不用。

## 3. 已验证走不通的渠道

| 渠道 | 症状 |
| --- | --- |
| SteamGridDB | API 需 key；站点是 SPA，`/search/grids` 返回空壳 |
| GameFAQs / TheGamesDB / MobyGames / metacritic / nintendolife | 403 |
| igdb.com 网站 | 403（图片 CDN `images.igdb.com` 反而通） |
| dekudeals（2:3 箱绘宝库） / vgchartz / eshop-prices | 连不上（`000`）或 403 |
| Fandom / Zelda Wiki 的 HTML | 403（`api.php` 能通，但条目页里往往没有图） |
| searx 公共实例（searx.be、paulgo.io、priv.au…） | bot 校验，图片搜索全挂 |
| DuckDuckGo 图片 JSON（`i.js`） | vqd challenge |
| Bing / Google 图片 | 本网络下结果被过滤或与查询无关（搜游戏返回毫不相干的内容） |
| Wayback `/cdx/` 批量查询 | 高频访问 429；单条 `web.archive.org/web/<ts>/<url>` 仍可用 |
| GitHub `api.github.com` | 需要认证 |

`r.jina.ai`（无 key 的页面渲染）能通，但对 SPA 站点拿不到渲染后的结果，价值有限。

## 4. banner 必须补，否则不算匹配完成

桌面端把"缺海报"定义为 `!ArtworkIsCover || BannerArtwork is null`（`LibraryViewModel.MissingPosters`）。**只放竖图，条目仍留在"海报补全"列表里**，继续旅程和详情卡顶部也没有横图。

- 有干净的官方横图 → 直接用。
- 没有 → 从竖图生成（下面第 5 节）。

## 5. 从竖图生成 16:9 banner 的正确做法

```powershell
local-cover-tool.ps1 -Action Install -DataKey <key> -ImageUrl <igdb url>   # 一次搞定竖图 + 横图
local-cover-tool.ps1 -Action Banner  -DataKey <key>                        # 只重算横图
local-cover-tool.ps1 -Action Check   -DataKey <key>                        # 校验尺寸/体积/可解码
```

配方要点（脚本已实现，手改图时照做）：

1. 竖图按高度铺满 1080 → 居中，左右留白。
2. 留白用**竖图自己的边缘像素**横向填充（逐行读回合成后的边界列再填），这样纵向渐变天然连续。
3. 为什么不能偷懒：
   - **别用"整图高斯模糊 + 压暗"当背景**：竖图矩形的边缘会形成一个明显的亮框。
   - **别直接用固定源列拉伸**：GDI+ 重采样图片边缘和拉伸列的结果差 5–13 个色阶，接缝处会显出淡淡的方块。
   - 逐行复制边界像素是唯一能把接缝压到 0–1 个色阶的做法（实测最大差值 ≤3，仅 9 行）。
4. 成品 1920×1080、JPEG q92、约 280 KiB。

## 6. 桌面端硬约束（`GameHelper.Desktop\LocalGameArtwork`）

- 文件 ≤ 5 MiB；宽高各 200–8192；必须是 WIC 能解码的位图。竖图按 `DecodePixelWidth=320` 解码，横图按 1280。
- 卡片 164×246（2:3）**cover 裁剪**（`Math.Max` 缩放 + `CropY`）：3:4 竖图左右各裁约 4%（安全，`visible-in-2:3-card 89%`）；16:9 只剩中间 37%（不可用）。
- banner 槽要求 `PixelWidth >= 200 && PixelWidth >= PixelHeight`（`IsWideBannerImage`）。把竖图改名成 `.banner.jpg` 不会被采用。
- 本地封面只在**没有 Steam 身份**时使用；有 AppID 时 Steam 海报优先。
- 生效：`covers` 在每次 `LoadArtworkAsync` 重新读文件，游戏库点"刷新"即可，不用重启后台或桌面进程（`_links` 那种构造期缓存只影响 AppID 关联，与本地封面无关）。

## 7. 收尾检查清单

```powershell
poster-tool.ps1 -Action List     # 目标 dataKey 从无封面列表消失
poster-tool.ps1 -Action Verify   # missing poster file: 0
local-cover-tool.ps1 -Action Check -DataKey <key>   # poster / banner 双 PASS
```

- SQLite 模式下不需要动数据库：本地封面不写 `artwork_links`。
- 汇报时写清图源（IGDB cover_id）、原始尺寸、是否生成了 banner，以及"点刷新即可见"。
