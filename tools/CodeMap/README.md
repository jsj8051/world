# World 代码地图

在仓库根目录运行。使用项目现有的 .NET SDK、Godot C# 依赖和 SDK 自带的 Roslyn，无需安装 IDE 插件。首次构建需要能还原项目依赖。

```powershell
dotnet run --project tools/CodeMap -- --sample
```

完成后在浏览器中打开 [bin/report/index.html](bin/report/index.html)。报告内嵌数据，可离线查看。每次运行更新同目录的 HTML 和 [code-map.json](bin/report/code-map.json)，两者均为本地构建产物。若当前工作区无法编译，应先修复构建问题，旧报告中的时间可用于判断是否已更新。

| 参数 | 行为 |
| --- | --- |
| 不带参数 | 仅分析静态代码，不生成世界 |
| `--sample` | 额外运行一次独立的 Regional 静态生成，H3 res2，种子 42，需 Windows x64 及仓库的 h3.dll |
| `--trace 路径` | 读取通过 `GenerationRecord.ToJson()` 导出的 JSON，显示该次记录，不重放世界。路径相对于调用目录 |

```powershell
dotnet run --project tools/CodeMap
dotnet run --project tools/CodeMap -- --trace runs/generation.json
```

## 从哪里开始看

- 在“目录依赖”中选 Application，查看与 Infrastructure 的双向引用。展开目录文件，再选中方法可逐级查看引用方与目标。用浏览器后退回到上一个节点。
- 在“文件引用”中勾选“从 UI 和 Runtime 无法到达”，可定位相互引用但未接入这些入口的文件组。独立生成、外部接口或仅测试使用的文件也可能出现。
- 在“方法与复杂度”中搜索 `WorldGenerationJob.Run` 或 `MapBrowseJob.Run`，分别查看生成和读档入口。下拉菜单可筛选分支估值、未见引用或仅测试引用的方法。
- 在“生成记录”中选择 hydrology，查看输入端口、调用的规则、耗时和直接使用结果的步骤。这里的箭头沿数据流向，其余页面的箭头指向依赖项。外部记录可能来自另一版代码。

## 分析范围

工具通过 [Capture.targets](Capture.targets) 在本次 Debug 构建中记录源文件、引用、语言版本和预处理符号。按 World.Simulation、world、World.Tests.Local 的顺序解析编译单元，使用 Godot 生成代码完成类型绑定。项目依赖改变后可先运行 `dotnet restore tests/World.Tests.Local` 更新本地资产。

- 数量只统计实际编译的 scripts 下的 C# 源文件。tests/scenes 和本地测试用于识别测试引用。自动生成代码、归档和本工具不计入生产规模。
- 方法引用包含显式构造调用和方法组。属性或字段初始化对方法的引用计入使用判断，缺少外层方法时不绘制方法边。
- 分支估值从 1 开始，累计条件、循环、catch、switch 分支、when、三元、短路和空合并表达式。局部函数和匿名函数并入外层，属性访问器不单列。15 是排序筛选阈值。
- 未引用筛选排除常见特殊成员、接口实现、重写方法和带特性的方法。结果仍需核对引擎入口、反射、外部 API 及隐式调用。互相引用的孤立模块不能靠单个方法的引用次数识别。
- JSON 的文件边和方法边为两个下标组成的数组，依次表示来源和目标。下标只在本次报告内有效。工具不执行删除或修改游戏代码。
