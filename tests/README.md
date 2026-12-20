# tests —— 测试与诊断代码

生产树（`scripts/`、`scenes/`）只放游戏运行所需的代码与资源；测试、诊断、基准一律放这里。

| 内容 | 约定 |
|---|---|
| 单元测试工程 | `tests/<ProjectName>/`，`world.csproj` 已排除 `tests/**` ⇒ 不进游戏程序集 |
| 回归 / 冒烟脚本 | `tests/verify.sh`（Rebuild、固定世界样本、地图保存与文明接入、无头生成 res4 地图） |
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

- 地理生成直接运行到最终地图。气候套件覆盖水汽输运、湖泊蓄水及水量守恒，生产套件覆盖后台任务的完成和取消。
- 河网形态诊断可运行 `dotnet run --project tests/World.Tests.Local -- --river-network-audit 4 42 tests/World.Tests.Local/bin/river-audit/seed42`。报告列出长直路径、填洼区占比、造山前的地表对照和四档显示等级。CSV 记录逐格位置、高程、流向、流量和等级。
- 静态生成回归（真 H3 网格，支持 res2 和 res4）：
  `powershell -ExecutionPolicy Bypass -File tests/verify-world.ps1 -Resolution 2|4`。
  两次独立生成比较网格/地质/地形/气候/水文/索引指纹；宽松物理范围用于拦截明显退化，stage timings 只报告不设门槛。
  GitHub Actions 的 `workflow_dispatch` 可选 res2/res4，并上传 JSON 报告。
- 全链诊断（真 H3 网格，需原生库）：
  `dotnet run --project tests/World.Tests.Local -- --world 4`（打印各场读数与气候耗时）。
- 逐格热力气压响应验收（真 H3 res4、Earthlike seed 42，需原生库）：
  `dotnet run --project tests/World.Tests.Local -- --pressure-response`。
  通过地理地图生成入口生成世界，重放真实月温得到的气压，核对生产并行结果逐位一致；只交换正常月温输入中的冷热区域，检查默认粗层平滑和上采样后的降压/升压位置交换，并验证 12 个月三档风切向、有限且有界。再固定海平面等效月温与几何、将海陆分布改成全陆，确认均匀温度及区域冷热两种输入下的最终气压都逐位一致；单独将连续背景交给生产风场求解，检查两半球的信风、西风与极地东风方向。合成网格的均匀温度无海岸定位、温差经度平移、冷热交换、海洋及全陆响应、海岸距离独立性、旧参数兼容、同步增温和长期温差，以及连续背景的南北对称、季节移动、极点光滑性、生产接线和自转风场响应由 `climate` 套件覆盖。自转验证不宣称背景带宽或强度已经完成非地球自转标定。
- 真实季风风场专项诊断：`dotnet run --project tests/World.Tests.Local -- --monsoon-wind`。
  按地理地图生成入口生成 H3 res4 的 Earthlike/42、Pangea/7、Archipelago/123 静态地图，不修改生产参数。测量 5–50°N/S 海岸，海陆相邻格风矢量平均后投影到共享边中点切平面，使用 DJF/JJA 三个月矢量均值，并按半球确定冬夏。严格条件为两季显示风速均 ≥0.05、转向 ≥120°、冬季离岸分量 >0.02、夏季向岸分量 >0.02；覆盖按真实海岸边长加权。速度是 0–1 显示代理量，不是 m/s，也不验收季风雨。
  输出到 `tests/World.Tests.Local/bin/monsoon/report.json` 和每样本的逐边 CSV（含坐标、海岸朝向、陆块面积、月法向风和季节指标）。诊断同时用相同生产求解器分别重放完整、仅背景、仅区域热力强迫；完整风必须与生产事实逐位一致。`ThermalRequiredShare` 表示完整风达严格条件、仅背景对照不达条件的岸段占全部取样岸长的比例，不能把各自经过非线性饱和的分量风直接相加。
  `python tests/render_monsoon_audit.py`（需要 Pillow）检查 CSV 与 JSON 覆盖一致性，输出 `coverage-and-sensitivity.json` 和 `coastal-reversal.png`。阈值敏感性只提高强度或角度门槛，不对已被静风过滤的样本臆测转向角。诊断退出码 0 表示测量完成及重放一致，不代表普遍季风已验收。
- 固定面积与纬度的陆块破碎化实验：`dotnet run --project tests/World.Tests.Local -- --controlled-monsoon`。
  在 2°、1° 规则球面网格上，逐纬度行严格保持 1/3 格子为陆地、陆地纬度范围为 ±50°，用相同球面面积权重验证陆地面积逐位一致。三组实际连通分量为 1 块大陆、8 块大陆、750 个小岛；陆地全为 +100m，海底全为 −1000m。调用原有 `TemperatureModel → MonthlyClimate`，默认 `ClimateSpec` 不改，使用共同的无洋流冷暖、无湿润降温输入基线；因此是温度—气压—风链的受控干实验，不是完整随机世界或 H3 地形生成验收。
  海岸统计保留原严格门槛，同时单独报告连续的季节风变化量。匹配统计只取 10–40°N/S 的东、西侧海岸，并给每个纬度行和朝向相同权重，排除海岸总长度、纬度与朝向数量的偏置。输出为 `tests/World.Tests.Local/bin/controlled-monsoon/report.json`、逐格温压季幅和逐海岸观测 CSV；`python tests/render_controlled_monsoon.py`（Pillow）生成 `controlled-comparison.png`。
- 热力气压平滑消融：`dotnet run --project tests/World.Tests.Local -- --pressure-smoothing`。
  复用上述精确匹配地形和相同生产月温，对照原有 650km 卷积加细层收尾平滑与完全不平滑的逐格热力气压。纬带参考温度的构造不变。测试从生产正常工作缓冲的 `CoarseAnomaly` 读取卷积前响应；受控网格使用恒等粗层，故保留逐格原值，没有添加生产测试开关或覆盖温度参数。两种处理都交给同一个生产风场求解器。输出 `tests/World.Tests.Local/bin/pressure-smoothing/report.json`，包含区域气压季幅、海岸压力势梯度 P95、跨岸风矢量跳变 P95、显示风速与饱和比例、匹配沿岸季节指标及正常流程重放误差。
- 测试工程带 `.gdignore`：Godot 不进这棵树，不生成 `.uid`。
- 退出码 0 = 全绿；`.githooks/pre-commit` 跑默认快速套件，`.github/workflows/ci.yml` 用 `--all` 跑全量套件。
- 改 `tests/` 下的工程名时，同步改 `world.csproj` 的 `InternalsVisibleTo`（测试直测 internal 纯函数）。

## 季风风场实测基线（2026-11-22）

上述默认口径下，两半球合并、按取样海岸长度加权：

| 样本 | 地面严格反转 | 低空严格反转 | 地面：仅背景时不再达标 | 低空：仅背景时不再达标 |
|---|---:|---:|---:|---:|
| Earthlike / 42 | 16.42% | 15.47% | 2.63% | 1.20% |
| Pangea / 7 | 11.59% | 10.24% | 3.17% | 2.91% |
| Archipelago / 123 | 9.89% | 10.32% | 2.48% | 2.62% |

后两列的分母同样是全部取样海岸长度。三个样本各有 288122 格，完整风重放误差均为零。最高门槛组合（两季速度 ≥0.1、岸向分量 >0.05、转向 ≥120°）仍有约 7.7–13.9% 海岸达标，表明部分反转不是静风转向假象。

结果支持“存在局部季风型风场”，尚不足以认定“广泛、由区域热力差异支撑的季风系统已验收”：大量严格反转在仅背景对照中也存在，主要集中在背景气压带季移扫过的纬度。仅热力强迫下出现冬离岸、夏向岸、但完整风不再满足该法向反转的海岸占 17–29%。需要热力响应才能达严格条件的最大三个连通岸段，在不同样本/风档中约为 157–614 km、3–20 个沿海格；这里的连通性只指满足条件的沿海陆格邻接图，不是内陆季风覆盖面积。下一步若继续改进，应先研究背景与区域热力梯度的相对强度及海岸方向，而不是直接增加季风标签或经验增益。

120° 仅借用[经典季风风向指标](https://doi.org/10.1016/S0074-6142(08)60601-4)。本诊断使用季节平均而非其一月/七月定义，没有逐日风向频率、天气持续性或物理风速资格判断。

## 陆块破碎化受控实验（2026-11-22）

三组陆地总面积均为 130244018.113 km²，且每条纬度行的面积完全一致。1° 网格结果如下，温度和气压列均为陆地面积加权的逐格月值极差：

| 实际布局 | 月温季幅（°C） | 区域热力气压季幅（hPa） | 匹配海岸：热力作用引起的最终地面风季节变化 | 匹配海岸：严格地面风反转率 |
|---|---:|---:|---:|---:|
| 1 块大陆 | 14.628 | 5.844 | 0.2578 | 15.00% |
| 8 块大陆 | 12.977 | 4.071 | 0.2575 | 15.00% |
| 750 个小岛 | 10.840 | 0.109 | 0.0039 | 15.00% |

“热力作用引起的最终风季节变化”计算为完整风减仅背景风的夏冬变化矢量之差的模长，再对相同纬度/朝向分组等权平均；单位是 0–1 显示代理量，不是 m/s。它没有将两个非线性饱和后的分量风相加。六组实验的完整风重放误差均为零。2° 网格给出相同排序和沿岸结论，但小岛的微弱热力气压幅度随分辨率有变化（0.194 → 0.109 hPa），不应将其具体数值视为收敛的物理预测。

该实验确认：

- 大陆和小岛的差异确实进入了温度、气压及最终风场。严格反转率三组接近，是背景季移和二元转向门槛掩盖了连续热力效应，不能再单独用该比例衡量热力季风强弱。
- 超大陆相对数块大陆的优势体现在内部温度、气压季幅，尚未转化成明显更强的匹配沿岸风。匹配沿海陆格的温度季幅三组均为约 11.560°C；在生产月温模型中，第一层沿海格使用相同的局地储热和海洋交换率，不因大陆大小改变。气压继续使用 650km 热力平滑，当前没有额外的大陆尺度空气质量输运。这个结果定位了进一步研究的环节，不能据此增加按布局命名的季风倍率。
- 实验只改变规则化陆块的连通与破碎尺度，不包含随机海岸、山脉、洋流、降水反馈或多种大陆形状。因此不能用它替代真实生成世界的全面气候验收。

## 去掉热力气压平滑的消融结果（2026-11-22）

1° 受控网格、同纬同朝向岸段的最终地面风热力季节变化量如下，单位仍为 0–1 显示代理量：

| 布局 | 原有平滑 | 去掉热力响应全部空间平滑 |
|---|---:|---:|
| 1 块大陆 | 0.2578 | 0.8403 |
| 8 块大陆 | 0.2575 | 0.8406 |
| 750 个小岛 | 0.0039 | 0.8384 |

精确值以 JSON 报告为准。无平滑时三种布局的匹配沿岸热力风几乎相同；岛屿的弱响应在该受控实验中很大程度来自平滑消除了其小尺度热力气压异常。

单大陆海岸热力压力势梯度 P95 在 2° 无平滑时约为 0.00134m/s²，1° 时约为 0.00261m/s²；保留平滑时分别约为 0.000400 和 0.000446m/s²。小岛组的无平滑跨岸地面风矢量跳变 P95 从 2° 的 0.554 增至 1° 的 0.757，原有平滑则从 0.259 到 0.248。所有风均有限，陆地月样本中显示风速超过 0.95 的面积占比均为零；因此问题不是显示风数值发散，而是海岸梯度和局地风对网格变细明显敏感。

该消融不支持直接删除平滑作为超大陆方案：它既没有让超大陆比数块大陆产生明显额外沿岸响应，也把小岛响应放大到了大陆量级。合理的后续问题是如何明确热力气压的物理尺度与数值滤波各自职责，不能以“去平滑后风变强”作为季风模型改善的判据。结论仅针对这组规则球面干实验，尚未覆盖真实 H3 地形上的全部细节。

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
