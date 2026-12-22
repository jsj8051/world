# tests —— 测试与诊断代码

查看生产文件依赖、方法复杂度、测试引用和实际生成步骤，参见[本地代码地图](../tools/CodeMap/README.md)。

生产树（`scripts/`、`scenes/`）只放游戏运行所需的代码与资源；测试、诊断、基准一律放这里。

| 内容 | 约定 |
|---|---|
| 单元测试工程 | `tests/<ProjectName>/`，`world.csproj` 已排除 `tests/**` ⇒ 不进游戏程序集 |
| 回归 / 冒烟脚本 | `tests/verify.sh`（Rebuild、固定世界样本、地图保存与文明接入、无头生成 res4 地图） |
| 分级气候与地图 | `--suite climate,terrain,map` 验证地貌、季风分区、季节等级、河流和存档。[分区规则](../docs/设计-气候链（月温度·风·洋流）.md) |
| 地理生成对照 | `dotnet run -c Release --project tests/World.Tests.Local -- --geography-audit` 在四种布局上分别启用和关闭地形雨影，输出降水、风向、河道和流域面积对照。加 `--validation` 切换到另外四个种子。[统计口径与结果](../docs/审查-地理地图生成与真实感.md) |
| 整图生成性能 | `dotnet run --project tests/World.Tests.Local -c Release -- --generation-profile runs/profile.csv 1` 每轮按固定顺序生成四种正式地图，按阶段记录耗时、进程 CPU 时间、托管分配量和 GC 暂停。请指定新文件名。[对照结果与测量口径](../docs/验证-地图生成性能.md) |
| 地图质量评估 | `./tests/verify-world-quality.ps1` 对四种布局各生成五张正式地图，输出统计表、内流盆地明细、待检查项、流域图、分层设色地形图、降水群系图、河网图、地貌与内陆景观局部对照图，以及大陆与浅海等面积对照图。加 `-Validation` 使用另 20 个种子，加 `-Before <同组上次输出目录>` 生成对照。[首轮说明](../docs/验证-大陆与水系.md) · [高地流域与群岛](../docs/验证-高地流域与群岛.md) · [大陆轮廓与山系](../docs/验证-大陆轮廓与山系.md) · [气候与群系过渡](../docs/验证-气候与群系过渡.md) · [河网与湖泊](../docs/验证-河网与湖泊.md) · [地图自然观感](../docs/验证-地图自然观感.md) · [区域地貌](../docs/验证-区域地貌.md) · [内陆景观](../docs/验证-内陆景观.md) · [大陆形态](../docs/验证-大陆形态.md) |
| 静态地图回归 | `tests/verify-world.ps1 -Resolution 2|4`；固定 Earthlike/Pangea/Archipelago 种子，每样本独立生成两次，比较阶段指纹并校验地图快照 |
| 回归报告 | 默认写入 `tests/World.Tests.Local/bin/regression/report.json`（构建产物目录）；可用 `-ReportPath` 指定位置 |
| 诊断场景 | `tests/scenes/`，不要放回 `scenes/`；脚本指 `res://tests/...` |

`tests/verify.sh` 用法：

```bash
GODOT_EXE=/path/to/godot_console.exe bash tests/verify.sh
```

当前状态：**已有 `World.Tests.Local`**（纯 C# 控制台跑器，不启引擎、不碰 H3 原生库）：

```bash
dotnet run --project tests/World.Tests.Local              # 默认快速套件（跳过 production）
dotnet run --project tests/World.Tests.Local -- --all     # 全量套件（CI 使用）
dotnet run --project tests/World.Tests.Local -- --list    # 列出套件与用例数
dotnet run --project tests/World.Tests.Local -- --suite climate,terrain,map
dotnet run -c Release --project tests/World.Tests.Local -- --suite earthlike
dotnet run -c Release --project tests/World.Tests.Local -- --static-landscape-audit Regional 42
```

- 地理生成直接运行到最终地图。地形套件检查河系入海或止于内流盆地，地图套件用移除湖泊生成前保存的 `Fixtures/lakes-v4.wmap` 检查当前格式下湖面、河湖连接与取水的往返一致性，并验证非当前版本在清单入口被拒绝，生产套件覆盖后台任务的完成和取消。
- 河网形态诊断可运行 `dotnet run --project tests/World.Tests.Local -- --river-network-audit 4 42 tests/World.Tests.Local/bin/river-audit/seed42`。报告列出长直路径、填洼区占比、造山前的地表对照和四档显示等级。CSV 记录逐格位置、高程、流向、流量和等级。
- 静态生成回归（真 H3 网格，支持 res2 和 res4）：
  `powershell -ExecutionPolicy Bypass -File tests/verify-world.ps1 -Resolution 2|4`。
  两次独立生成比较网格、地质、地形、气候、水文、索引和群系指纹。群系直接取自运行期地图，其余取自快照。宽松物理范围用于拦截明显退化，阶段耗时只报告不设门槛。
  GitHub Actions 的 `workflow_dispatch` 可选 res2/res4，并上传 JSON 报告。
- 全链诊断（真 H3 网格，需原生库）：
  `dotnet run --project tests/World.Tests.Local -- --world 4`（打印各场读数与整图生成耗时）。
- 生成参数和气候等级使用 `dotnet run --project tests/World.Tests.Local -c Release -- --suite climate,config` 验证。
- 测试工程带 `.gdignore`：Godot 不进这棵树，不生成 `.uid`。
- 退出码 0 = 全绿；`.githooks/pre-commit` 跑默认快速套件，`.github/workflows/ci.yml` 用 `--all` 跑全量套件。
- 改 `tests/` 下的工程名时，同步改 `world.csproj` 的 `InternalsVisibleTo`（测试直测 internal 纯函数）。

## 地图查看器检查

先执行 `dotnet build world.csproj --configuration Debug`，再用 Godot Mono 控制台程序运行：

```powershell
& $godot --headless --path . res://tests/scenes/WorldPresentationCheck.tscn
& $godot --headless --path . res://tests/scenes/MapBrowserLoadCheck.tscn -- userdata/saves/map_20261123_233153_155.wmap
& $godot --headless --path . res://tests/scenes/MapBrowserLoadCheck.tscn -- userdata/saves/__missing_viewer_check__.wmap --expect-failure
& $godot --headless --path . res://tests/scenes/MapBrowserLoadCheck.tscn -- userdata/saves/map_20261123_233153_155.wmap --cancel
& $godot --headless --path . res://tests/scenes/WorldGenerationLoadCheck.tscn
```

`$godot` 为本机 Godot Mono 可执行文件路径；成功加载和取消检查的参数可替换为现有地图相对路径。查看器检查覆盖共用场景、地理与无自然图层组合、重复配置拒绝、交互门禁和失败图层清理；逻辑跑器覆盖内容注入和订阅释放。当前 `verify.sh` 未自动包含独立查看器及浏览加载检查。

地理地图生成可运行 `dotnet run --project tests/World.Tests.Local -c Release -- --suite production`。测试覆盖所有布局、取消、res4 一次生成、地形图像渲染、临时地图库保存与读取，以及文明推进。
