# 托管配套动作与启动期间游戏库响应

范围为 [#47](https://github.com/hxy91819/GameHelper/issues/47) 和 [#48](https://github.com/hxy91819/GameHelper/issues/48)。基线为 `3818a21`，候选包含共享托管与游戏库连接分流。同一台 Windows 11（26100，Ryzen 7 9700X），两个独立的 self-contained `win-x64` Release 发布目录，真实后台与命名管道，独立数据目录和无窗口进程替身。未使用用户游戏库或现有配套进程。

## 托管动作对照

各版本用一个已就绪的隔离宿主。一次无动作请求做公共预热后，交替请求 0、1、3 个动作，每档 6 个首启样本和 6 个相同参数复用样本。每批结束后，释放动作并等待守护全部退出，下批首启含守护启动。耗时从发出 `Launch` IPC 计至响应，含本地动作派发、进程创建和返回的游戏库快照，不含实体游戏加载或可操作时间。P95 取 nearest-rank，6 个样本时等于最大值，不作稳定尾延迟保证。

| 动作数 | 首启 P95，基线 → 候选 | 复用中位数，基线 → 候选 | 守护进程数，基线 → 候选 |
| ---: | ---: | ---: | ---: |
| 0 | 19.6 → 17.9 ms | 18.2 → 16.6 ms | 0 → 0 |
| 1 | 690.7 → 241.7 ms | 19.6 → 17.4 ms | 1 → 1 |
| 3 | 827.6 → 88.7 ms | 21.3 → 19.0 ms | 3 → 1 |

单动作两版本都出现首尾波动，不能用这两项 P95 推断三个动作绝对比一个更快。首启中位数在 1 个动作时为 241.1 → 63.9 ms，3 个动作时为 622.7 → 70.8 ms。

不能只删除守护。微软的 Job 生命周期约定是最后一个句柄关闭且关联进程退出才销毁对象。本机无守护试验中，关联进程仍活着，但四项真实进程回归均无法按名称重新打开 Job 完成退出清理。候选在受管进程恢复执行前移交 Job 查询句柄，发布版回归先运行两个动作，再只强杀运行时根进程，确认新运行时复用原进程且不创建第二个守护。进程树、根进程提前退出、不同 DataKey、用户独立进程与退出清理另由 `OwnedActionProcessesTests` 覆盖。[微软 Job Objects 文档](https://learn.microsoft.com/en-us/windows/win32/procthread/job-objects)

## 启动期间列表读取

同一个命名管道端到端用例用文件闩锁挂住真实启动前动作，直到测试端主动释放。基线在独立 `List` 连接阶段约 2014 ms 后超时，释放之后，原 `Launch` 仍成功（约 2461 ms，包含等待）。最终候选的独立列表连接约 0.14 ms 建立、33.60 ms 返回，动作仍在等待。只读连接拒绝启动请求，普通连接同样保持两秒连接超时，释放后原启动成功。测试确认问题在连接排队，不把这两秒归入配套动作自身执行时间。

## 复测入口

在管理员 Windows shell 执行。分别指定同机发布的基线和候选 `GameHelper.ConsoleHost.exe`，加 `GAMEHELPER_DATA_DIR` 隔离 testhost 数据。`COMPANION` 数据行按动作数、样本号、首启毫秒、复用毫秒、守护数输出。

```powershell
$env:GAMEHELPER_TEST_PUBLISH_EXE = '<隔离发布目录>\GameHelper.ConsoleHost.exe'
$env:GAMEHELPER_DATA_DIR = Join-Path $env:TEMP ('gh-companion-' + [Guid]::NewGuid().ToString('N'))
$env:GAMEHELPER_CONSOLEHOST_DISABLE_SINGLE_INSTANCE = '1'
$env:GAMEHELPER_MEASURE_COMPANIONS = '1'
dotnet test GameHelper.Tests/GameHelper.Tests.csproj -c Release --filter 'FullyQualifiedName~PublishedCompanionLaunchPerformanceBaseline|FullyQualifiedName~LibraryListRemainsReadableWhilePublishedLaunchWaitsForAction' --logger 'console;verbosity=detailed'
```

跑基线时另设 `GAMEHELPER_MEASURE_LEGACY_LIST=1`，让列表测量直接走旧版单一管道，该回归预期连接超时。候选不设置该变量。候选还验证只读连接拒绝启动请求、普通连接仍按旧有的两秒连接预算排队。时长只作结果记录，不作 CI 阈值。
