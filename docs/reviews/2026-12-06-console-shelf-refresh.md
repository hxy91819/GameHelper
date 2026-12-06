# 主机模式海报列表刷新对照（#49）

在同一台 Windows 机器使用隔离临时目录和假后端，对照 `3818a21` 与候选版本的 .NET 8 x64 Release 测试宿主。探针运行真实 WPF 主机窗口的内容树，不创建 HWND，不读取真实游戏库，不接手柄或网络。两份源码来自 `git archive 3818a21`。基线只补同一测试与不创建宿主窗口的测试支撑，原列表刷新和渲染路径未改。

固定 240 项，视口 1280×720，普通分类、空搜索、同一快照不变化。预热 8 次后在 STA 界面线程记录 30 次 `Reload` 加 `Measure`／`Arrange`／`UpdateLayout` 的耗时与 `GC.GetAllocatedBytesForCurrentThread` 增量；P95 取最近秩。测量不包含后端 IPC、完整视图模型应用、硬件输入或系统合成，结果不作为 CI 毫秒门槛。

| 每次界面刷新 | 基线 `3818a21` | 候选 |
| --- | ---: | ---: |
| 耗时 P50 | 152.225 ms | 0.086 ms |
| 耗时 P95 | 254.617 ms | 0.097 ms |
| 界面线程分配 P50 | 30,168,656 B | 48,648 B |
| 界面线程分配 P95 | 30,211,960 B | 48,936 B |

使用以下命令在隔离源码和数据目录中重跑。日常回归不启用测量变量，不比较时间。

```powershell
$env:GAMEHELPER_DATA_DIR = '<各次不同的临时数据目录>'
$env:GAMEHELPER_CONSOLEHOST_DISABLE_SINGLE_INSTANCE = '1'
$env:GAMEHELPER_MEASURE_CONSOLE_SHELF = '1'
dotnet test GameHelper.Tests/GameHelper.Tests.csproj -c Release --filter FullyQualifiedName~ConsoleShelfRefreshTests --logger 'console;verbosity=detailed'
```

基线在重复快照换掉 `ItemsSource` 的断言处失败，候选通过。候选还验证了原选中项与已生成容器保持同一实例，成员增删和排序变化能应用，配置修订替换后按 `DataKey` 保留选择。另用独立请求身份验证错误身份不触发最小化、匹配身份触发最小化、同一列表刷新仍更新运行操作文字并在本次会话结束时展示一次评分邀请。无原生窗口的回归不替代真实游戏的前台焦点验收。

隔离 Release 主机与窗口交接专项 38 通过、1 项既有前台焦点用例按默认设置跳过，输入层 65 通过。浅／深桌面主题和两种视口下的 4 项真实 WPF 海报视觉断言均通过，离屏截图核对选中态、占位和支持说明保持原样。
