# GameHelper 桌面端闭环与能力演进：使用者要求帳

## 2026-10-26 起（桌面端闭环与能力扩展）

| 日期 | 要求 | 狀態 | 結果 | 材料 |
| --- | --- | --- | --- | --- |
| 12-06 | 实测 ETW 突发交付和 SQLite 启动前读取，再决定是否优化 | 完成 | ETW 身份探测 P95 0.035 ms，延迟主要在事件到达读线程前。SQLite 查询 P95 冷读 4.21 ms、热读 1.74 ms、WAL 写入争用下 0.89 ms。两项均无证据支持另开实现票 | [基线与复测](../reviews/2026-12-06-runtime-performance-baselines.md)，[#51](https://github.com/hxy91819/GameHelper/issues/51)，[#52](https://github.com/hxy91819/GameHelper/issues/52) |
| 12-06 | 降低托管配套程序首次启动开销，慢动作期间游戏库列表仍可读 | 完成 | 同机隔离 3 项动作首启 P95 827.6 → 88.7 ms，守护 3 → 1。保留重启复用与进程树清理。挂起动作后的独立列表请求从连接超时变为释放前成功 | [发布版回归及对照记录](../reviews/2026-12-06-companion-performance.md)，[#47](https://github.com/hxy91819/GameHelper/issues/47)，[#48](https://github.com/hxy91819/GameHelper/issues/48) |
| 12-06 | 私人收藏密码验证与保存不阻塞窗口 | 完成 | 桌面和主机后台串行执行，重复提交被拦截，关闭或离开后的结果不会解锁。保留 PBKDF2 强度和凭据格式，隔离 WPF 回归覆盖取消、错误和成功 | [私人收藏说明](../guides/game-library.md#私人收藏--默认隐藏)，[#50](https://github.com/hxy91819/GameHelper/issues/50) |
| 11-12 | 私人收藏改成需要密码才能用 | 完成 | 首次进入设置 4–32 位字母或数字密码，桌面与主机进入前验证、离开即重新锁定；未设密码拒绝新增私人标记；PBKDF2 加盐哈希只存本机，不进 SQLite/备份/sync；构建 0 错误，隔离数据全量 1340 过/5 既有跳过，WPF 设置/输入/错误态截图核对，直接部署 PID 32068，无控制台、数据/ETW/IPC 健康 | commit 648ddcc；[游戏库说明](../guides/game-library.md#私人收藏--默认隐藏) |
| 11-09 | 海报任务可以按 auto 权限重新启动 | 採納 | 默认配置确认已为 auto；停止原运行回合后在同一线程以 auto 续跑，保留任务上下文与已完成工作 | BB 线程 thr_263gxu3yuw；會話回覆 11-09 |
| 11-09 | 放大页面时海报保持默认尺寸，用更多列容纳更多游戏 | 完成 | 海报固定 164×246，窄/默认/宽窗口 3/4/7 列且末行不拉伸；构建通过，全量 1391 过/5 既有跳过、新产物端到端 10 过/2 既有跳过，独立审查 clean；已直接更新本机，PID 12612，后台无控制台、权限/数据/ETW 与 IPC 健康，父线程复核存活、无控制台和 IPC 成功 | commit 5309645；BB 线程 thr_263gxu3yuw；审查 thr_u3ws95zcqp；[游戏库说明](../guides/game-library.md) |
| 11-09 | 维护派发默认值：simple 用 DeepSeek Harness 4.1 Flash/max，medium 用 Codex 6.1 Sol/medium，complex 用 high | 採納 | 用户级配置已保存，三档 dry-run 校验通过，首个 simple 任务实际按新默认派发 | 本机 C:/Users/Administrator/.config/bb-dispatch/config.yaml；會話回覆 11-09 |
| 10-30 | 托盘品牌图标看起来分辨率低，继续优化 | 完成 | 实测 DPI unaware 把所需 32×32 加载为 16×16；按任务栏 DPI 选图，补缺档缩小与尺寸变化重载，原生验证/回归/独立审查通过，发布目录验证原生 32×32，已更新本机 | [启动与托盘](../guides/startup.md#托盘快捷操作) |
| 10-30 | 结束评分横排五颗星，左至右 1–5 星，点中直接保存 | 完成 | 桌面与主机一致的直接评分，保留失败输入与版本冲突保护；完整测试与实际 WPF 通过，已更新本机 | [评分指南](../guides/playtime-dashboard.md#本局打分与会话回顾) |
| 10-30 | 右下角托盘似乎没有图标，排查并优化 | 完成 | 实测已注册且位于主任务栏，未复现缺失；换为六尺寸内嵌高对比淡紫白 G，原生注册/恢复/清理通过，部署后确认存在 | [托盘说明](../guides/startup.md#托盘快捷操作) |
| 10-26 | 倍速切换快捷键支持全局默认，设置页面要有 | 完成 | `cheatEngine.speedHotkeys` 全局默认，游戏自有非空列表整体替换；全局设置页可逐行编辑；Linux 编译 0 错误、相关 158 测试通过，待 Windows 部署 | commit 7f04da8 |
| 10-26 | 阶段 5 手帐原型选择保留项 | 完成 | 用户只选 A；五种状态（含原型“全成就”）、通关日期、短评、档案筛选，侧存储不入 config 不同步 | commit 690a02b |
| 10-27 | 游戏扫描优化：记住扫过的目录、只显示新游戏、忽略列表（按建议做） | 完成 | 最近 6 个目录一键重扫；默认收起已在库与忽略目录；`config.yml.desktop-scan.json` 保存；待 Windows 部署 | commit 6b52391 |
| 10-27 | 实用功能建议：选定 3（启动前/退出后通用动作）、5（托盘快捷操作），另提年度/季度报告（程序统计 + 可选大模型点评） | 完成 | 方案已给；用户认可：年度+季度、OpenAI 兼容；10、11、报告（含本期通关）均已合入 main | commit faf377e |
| 10-27 | 理一理项目架构、清理屎山，确保长期可维护 | 完成 | 9.1–9.2、9.5 完成；9.6a 自动化服务 1395→1154 行（并发审查判定等价）；9.6b 第一段已提交（1154→907 行，含停止竞态与退订清理修复），重启代际隔离已修（变异验证），第二段拆出启动所有权与在途恢复（924→494 行），审查判定等价，补心跳补录测试；教训成规则 PR #44 已合并；整理已合入 main，Windows 实机待验；9.3a 配置单一事实源（加游戏字段 5–6 处→2 处；兼容审查：旧配置可读、回滚可读，保存范围、校验、写回格式三处回归已修复，写回与旧版逐字节一致）；9.3b 公共件收敛完成（AtomicFile 合并约 13 处副本，托盘与休息提醒共用消息窗口，MainWindow 433→291 行） | main 1b41fbc |
| 10-27 | 把整理提示词提炼成通用技能放进 mason-skills | 完成 | 新增 `codebase-tidy`（盘点→先锁行为→分步整理→每步 smoke→教训成规则独立 PR→报告），已软链全局 | mason-skills 8dcf04b |
| 10-27 | 引入 Peter 的 test-audit 并试跑评估效果 | 完成 | 改编版入库并接入 codebase-tidy；两条车道试跑找出 4 处空断言、1 个名实不符测试、1 个删 JSON 前需补的 YAML 契约，抽查属实 | mason-skills f282e35；會話回覆 10-27 |
| 10-27 | 区分哪些发现来自整理提示词、哪些来自 test-audit，并说明子 Agent 模型 | 完成 | 架构发现来自临时审计提示词，测试发现来自 test-audit；子 Agent 继承会话模型 Opus 5.5 | 會話回覆 10-27 |
| 10-27 | 不带参数启动 ConsoleHost：不需要兼容历史；migrate 可以清理 | 採納 | 无参数直接拉起 WPF 游戏库；migrate 与 PlaytimeMigrationMatcher 已删除 | 分支 refactor/remove-console-ui（ff4878b） |
| 10-27 | 以管家身份安排后续工作，不直接动手 | 採納 | 后续改动经 BB 子线程派发，管家只做判断、验收与工作簿维护 | 會話回覆 10-27 |
| 10-27 | 所有的都是你自己合并就行 | 採納 | 管家验收后直接合并 PR 与整合分支进 main；PR #44 与 refactor/tidy 已合入 1b41fbc；阶段 10、11 并行开工 | 會話回覆 10-27 |
| 10-27 | 做 Windows CI 验证（开源项目无额外费用） | 完成 | 已有 Windows 测试 CI；新增隔离实例运行验证 job（严格 ETW、库 IPC），首轮全绿 | commit 2e36892 |
| 10-28 | 本局结束后不强制地给体验打分、写一点想法，日后可回顾不同时间点的打分 | 完成 | 5 星 + 想法；结束 ≥10 分钟托盘邀请一次，可忽略；档案补评、详情评分时间线、报告平均分与最高分一局 | commit 5715a5f |
| 10-28 | 评估是否改善存储设计、引入更专业的存储 | 完成 | 用户同意迁 SQLite；ADR-0004 七批全部合入：全部用户数据入库，每日备份、健康检查、恢复与降级工具就绪 | commit 5715a5f |
| 10-28 | 关键决策上限不合理可调整，授权调整技能 | 完成 | 决策条数改为提醒不挡检查，一屏行数仍是硬上限；修复 reconcile --live 线程查询 | mason-skills 779b88b |
| 10-28 | 双击海报启动游戏；启动后窗口让出焦点，让游戏到最前面 | 完成 | 网格/列表海报双击走启动按钮同一命令；Desktop 与后台启动前放开前台锁，成功后最小化；置前效果待真机确认 | commit 6c19353 |

### 历史验证记录（由工作簿移入，原文保留）

2026-12-06 [后续性能优化 #46](https://github.com/hxy91819/GameHelper/issues/46)：`dotnet build GameHelper.sln` 0 错误。在隔离数据目录中对新发布产物执行 `dotnet test GameHelper.sln`，1,436 通过、6 项可选用例跳过。`verify-on-machine.ps1 -SkipDeploy -VerifyRuntime` 通过隔离 ETW、库 IPC、两次强杀续算及离线降级检查。独立复审通过，`verify-on-machine.ps1 -SkipVerify -Restart` 原子部署并启动无控制台后台，权限、数据目录、ETW、库 IPC 检查均通过。ETW/SQLite 探针未修改生产逻辑。

首轮 Windows CI 的托管子进程用例通过行为断言，但测试目录删除时守护程序映像仍被 Windows 锁定。清理改为对真实删除操作作有界重试，超时仍失败。不改生产行为，也不跳过进程树断言。[首次 CI](https://github.com/hxy91819/GameHelper/actions/runs/47642975167)

2026-11-09 海报部署验收备注：部署脚本日志输出 `Deploy complete`，外层包装进程因继承句柄未释放被结束并返回 -1；独立健康探针、无控制台探针与库 IPC 均通过，父线程再核实 PID 12612 的部署路径、无控制台与 IPC 就绪。部署按先部署后提交策略执行，manifest 保留部署前 HEAD 5455793 和当时 dirty files；功能最终提交为 5309645，无关 dirty files 仅为存档技能与文档，未混入其他产品代码。

同次只读检查还观察到计时异常：旧日志对仍在运行的 ACShadows PID 22656 记过 `Reconciling missing process stop`，22:41 会话按 0 秒关闭；新运行时随后以 `Via=path-hint, Own=False` 重新接管，IPC 起点为 23:07。异常发生在旧运行时，根因尚未定位，本次仅记录证据，未改游戏进程、设置或历史数据。证据位于本机 `C:/Users/Administrator/.bb/thread-storage/thr_263gxu3yuw/layout-verify/runtime-after-deploy.log` 和 `final-ipc-summary.json`，不将其归因于海报改动或宣称已修复。

2026-10-30 体验增补验证：Debug/Release 构建通过，隔离发布验证通过；完整 Release 测试 1278 通过、5 项既有可选跳过，评分专项 28 项通过。独立实际 WPF 验证桌面深浅主题与主机紧凑布局，点星提交/失败保留/防重/重载均通过；原生托盘验证注册、测试图标缺失检测、`TaskbarCreated` 恢复与清理。实测旧图标位于主任务栏且已注册，未复现未创建；改用六尺寸内嵌淡紫白 G 提高辨识度，不改系统通知区设置。独立 `autoreview` 子代理 clean；直接部署成功，PID 37084，无控制台、权限/数据/ETW 与游戏库 IPC 健康，更新后只读探针确认新托盘注册。

2026-10-30 托盘清晰度验证：Debug/Release 构建 0 错误，隔离源码快照强制重建与 `verify-on-machine.ps1 -SkipDeploy` 通过。快照基于 `git archive 7ff0fde` 加本轮三个源文件，不混入共享目录中的封面匹配 WIP。全量回归 1290 项通过、5 项既有可选跳过，1 项 ETW 检查受并行测试退出影响；未修改的 HEAD 基线也复现会话断言冲突，首轮还出现 ETW 资源不足与重复探针。等待其他测试宿主退出后，图标及两项受干扰的 ETW 回归独占复测 17/17 通过，所有 1291 项测试最终均已验证通过，未跳过失败断言或改动监控逻辑。独立 `autoreview` 子代理 clean，`git diff --check` 通过。

本轮部署使用原 `verify-on-machine.ps1` 的临时 UTF-8 BOM 副本，仅将源项目指向已验证快照、目标仓库指向原目录，仍以 `-SkipVerify -Restart` 执行相同的目录原子交换与全部健康探针；避免发布另一任务尚未提交的代码。部署成功，运行时 PID 21548，无控制台、权限/数据/ETW 与库 IPC 正常，托盘在主任务栏注册；从实际发布程序集加载原生图标确认 32×32。隔离原生测试覆盖 11 档 DPI、较大源图缩小、同尺寸复用、16→32 重载释放旧句柄和停止清理；未修改 ICO 或系统 DPI。更新前后在途游戏身份、原计时起点及 HDR 接管状态一致。

最终组合收尾：封面任务随后以 `fe1d275` / `c80b663` 提交，已在最新主干与托盘修复组合上重新执行 Release 构建、`verify-on-machine.ps1 -SkipDeploy`、完整 `dotnet test GameHelper.sln --configuration Release --no-build`，**1292 通过、5 项既有可选跳过、0 失败**。最后执行原目录的标准 `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify-on-machine.ps1 -SkipVerify -Restart`，运行时 PID 35432，完整健康探针、库 IPC 和原生托盘注册均通过；在途会话身份/起点及 HDR 接管状态保持一致。最终发布同时保留最新主干成果，临时隔离发布仅为前阶段验证记录。

2026-11-05 评分评论流程验证：`dotnet build GameHelper.sln` 0 错误；隔离数据下 `dotnet test GameHelper.sln` 共 1370 通过、5 项既有跳过、0 失败。真实 WPF 评分回归验证点选 1/3/5 星后保持窗口、继续写想法再保存关闭、失败保留、防重复及选星后取消零写入；离屏渲染确认提示和保存入口可见。`verify-on-machine.ps1 -SkipDeploy -VerifyRuntime` 通过（含两次强杀续算）；`verify-on-machine.ps1 -SkipVerify -Restart` 原子部署成功，PID 18588，无控制台、权限/数据/ETW 和库 IPC 健康。README、评分指南、主机使用／验收指南和 ADR 同步更新。

2026-11-12 私人收藏密码验证：`dotnet build GameHelper.sln` 0 错误；隔离数据全量 `dotnet test GameHelper.sln` 1340 通过、5 项既有可选跳过、0 失败；离屏 WPF 渲染核对设置、输入与错误三种对话框布局。`verify-on-machine.ps1 -SkipVerify -Restart` 原子换入发布目录后报告 PID 30668，完整性/数据目录/ETW 与库 IPC 通过；外层包装进程因继承句柄未退出被结束，运行时随之退出，随后以发布目录 `desktop\GameHelper.Desktop.exe --background` 重新拉起，PID 32068，无控制台探针、完整性/数据目录/ETW 与库 IPC 全部再次通过。该密码文件为本机侧车，不进入既有 SQLite 六类文档、备份或 sync。
