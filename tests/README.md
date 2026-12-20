# tests —— 测试与诊断代码

生产树（`scripts/`、`scenes/`）只放游戏运行所需的代码与资源；测试、诊断、基准一律放这里。

| 内容 | 约定 |
|---|---|
| 单元测试工程 | `tests/<ProjectName>/`，`world.csproj` 已排除 `tests/**` ⇒ 不进游戏程序集 |
| 回归 / 冒烟脚本 | `tests/verify.sh`（Rebuild、固定世界样本、物理演化诊断恢复、主世界 headless res4 单轮与跳转） |
| 旧静态基准回归 | `tests/verify-world.ps1 -Resolution 2|4`；固定 Earthlike/Pangea/Archipelago 种子，每样本独立生成两次，比较阶段指纹并校验地图快照 |
| 回归报告 | 默认写入 `tests/World.Tests.Local/bin/regression/report.json`（构建产物目录）；可用 `-ReportPath` 指定位置 |
| 诊断场景 | `tests/scenes/`，不要放回 `scenes/`；脚本指 `res://tests/...` |

`tests/verify.sh` 用法：

```bash
GODOT_EXE=/path/to/godot_console.exe bash tests/verify.sh
```

当前状态：**已有 `World.Tests.Local`**（纯 C# 控制台跑器，不启引擎、不碰 H3 原生库）：

```bash
dotnet run --project tests/World.Tests.Local              # 默认快速套件（跳过 evolution / production）
dotnet run --project tests/World.Tests.Local -- --all     # 全量套件（CI 使用）
dotnet run --project tests/World.Tests.Local -- --list    # 列出套件与用例数
dotnet run --project tests/World.Tests.Local -- --suite climate,sculpting
dotnet run --project tests/World.Tests.Local -- --suite plate-mechanics
dotnet run -c Release --project tests/World.Tests.Local -- --suite earthlike
dotnet run -c Release --project tests/World.Tests.Local -- --earthlike-audit 4 42 tests/World.Tests.Local/bin/earthlike/seed-42.json
```

完整 Earthlike 验收使用 `pwsh -File tests/verify-earthlike.ps1`，按顺序演化种子 42～51，每个世界运行 100 轮，输出逐世界 JSON 和汇总 CSV。已有完整报告时可加 `-SummarizeOnly`。默认报告目录为 `tests/World.Tests.Local/bin/earthlike/acceptance`，可用 `-ReportDirectory` 指定。单世界命令用于诊断，不计作整批通过。

按第 100 轮陆地真实面积逐个检查 25%～35%，单列未达标世界。山带按第 98～100 轮随动匹配，至少 6 个世界达标。脚本遇到陆地越界或山带不足会返回非零。其他地形数据独立报告。见[联合设计](../docs/设计-Earthlike地壳运动与地形目标.md)。

在单世界命令的 JSON 路径后追加 CSV 路径可导出每个 H3 格的十六进制编号、初始和末轮相对海拔（米）。`Continuity` 在固定位置统计海陆一致率、陆地交并比、原岸格保留率和出露淹没面积，另用初始陆地格心随运动逐轮示踪，按初始格面积报告末轮仍出露的比例和净位移。示踪点不代表可守恒的岩石体积。海岸进退累计量可重复计入同一位置。

性能对比可用 `--plate-fracture-audit 4 6 报告路径.json` 比较逐轮事实指纹和耗时，用 `--sculpting-batch-audit 4 6 batch 报告路径.json` 验证中间轮只推进状态时的末轮指纹。对比两个版本时使用同一 Release 配置，分别运行，单列含首次缓存的第 1 轮。设置环境变量 `WORLD_BUILD_PROFILE=1` 可查看分阶段耗时。

- 用例按 `core / sculpting / plate-mechanics / climate / terrain / evolution / map / app / config / production` 分套件，每个套件有自己的 `Suite.cs`，`Program.cs` 只做发现与调度。
- 大陆运动长期诊断：`dotnet run --project tests/World.Tests.Local -- --plate-motion-audit 2 100 42 tests/World.Tests.Local/bin/plate-motion/report.json`。参数依次是 H3 分辨率、轮数、种子和输出路径。固定 Earthlike 布局，记录同一初始地表指纹、陆地与陆壳分类面积、陆壳材料覆盖面积、淹没陆壳分类面积、洋壳出露面积、增厚与减薄体积折算的正常厚度等效面积、900 米以下及 1800 米以上面积比例、面积加权海拔中位数、最高海拔、活动板块数、按边长加权的板块边界相对位移均方根（km/轮，第 0 轮为空）、沉积体积、基岩累计剥蚀量和固体总体积误差，并将最后一轮逐格高程、壳型和板块写入同名 `.cells.csv`。宽度代理为 `2×面积/边界长度`，可比较同分辨率样本，不能把它当作大陆真实宽度或单独的地貌验收结论。每轮校验陆壳基岩与沉积物总体积等于初始库存加累计岩浆增生量（`ArcAccretionKm3`）、累计剥蚀与沉积库存相抵，以及高程有限。`plate-mechanics` 覆盖自动转角换算、亚格运动的边界速率与领地迁移、交接处的基底来源、俯冲弧与海沟的瞬时响应、陆缘弧地幔供给上限、洋陆汇聚的上盘基岩转移与停驱后侵蚀、网格细化下的接触阻力、板内速度重建与平均转角守恒、跨分辨率的山根总量和厚度、缩短新增量与既有山根隔离、粗节点内部压力、薄壳边缘受力方向和净力矩、共用岸格的裂谷分配、断裂后陆壳覆盖与洋底生成、持续汇聚增厚、持续牵引、洋龄搬运和冷却、山地挠曲、山根弱化、亚格伸展、减薄沉降、跨轮运动继承、运动接触残差、法向约束与自由切向、材料强度响应、停驱后的重力展宽、共同旋转不变性及实际搬运/高程参考接线。
  - 对照第 0 轮时，`SubmergedInitialLandKm2` 与 `EmergedLandKm2` 分别记录原陆地转海、原海面转陆的面积。两者之和是发生陆海转换的面积，差值决定总陆地面积的变化。`RetainedLandMeanAbsoluteHeightChangeM` 仅统计两期都露出水面的格子，按真实格面积加权。`ChangedPlateOwnerKm2` 受分裂合并影响，不能代替材料位移。
  - 输出路径后可选填初始板块编号和离初始板界的最少格数。用 `--plate-motion-audit 4 100 42 tests/World.Tests.Local/bin/plate-motion/interior.json 1 12` 跟踪 1 号板块距板界至少 12 圈的初始陆地，省去 12 则统计该板块全部初始陆地。板界格为第 0 圈，圈数只用于同分辨率比较。
- 造山逐轮诊断可运行 `dotnet run -c Release --project tests/World.Tests.Local -- --orogeny-audit 4 100 42 tests/World.Tests.Local/bin/orogeny/res4.json`。沿用大陆运动诊断的世界和守恒检查，第 0 轮只记录初始地表。后续每轮在测试侧重放球面投影、分摊和挠曲，会比普通诊断耗时。参数与各指标的含义见[造山过程验证](../docs/验证-造山过程.md)。
  - `Subsidence.Fixed` 在原位置取样，`Following` 每轮将格心示踪点按所在格的实际旋转推进，再读取落点所在格。两者都按初始面积加权。`MeanDisplacementKm` 是净位移的平均大圆距离，`ChangedPlateFraction` 是途中曾更换板块的初始面积占比。示踪点不追踪混合后的每一份岩石。
  - 平均海拔变化等于基底变化 `BaseChangeM`、剥蚀前壳厚支撑 `CrustSupportM`、表层物质交换的局部均衡响应 `SurfaceExchangeM`、挠曲修正 `FlexureM` 与剩余项 `OtherM` 之和。剩余项包括活动边界地形、洋底热沉降和舍入误差。平移影响采样位置，不能把位移距离再加到海拔变化上。
  - `TectonicTimeMa` 由配置的构造步长换算。`Motion.LandMedianKm` 取当轮开始时陆地格的局部切向位移中位数。`Motion` 中的 `Driven` 和 `Resolved` 分别表示接触求解前后的陆陆边界法向位移乘共享边长，按闭合与张开分别求和，单位为 km²/轮。`InteriorShorteningKm2` 和 `InteriorExtensionKm2` 估计同板陆壳内部的缩短和伸展。每条同板陆陆共享边的有符号法向位移乘边长后给两侧各分一半，先按格相加再分正负汇总。以上运动指标均以 km²/轮计。实际增厚和减薄用材料搬运及剥蚀后的体积异常另算。
- 河网形态诊断：`dotnet run --project tests/World.Tests.Local -- --river-network-audit 4 42 tests/World.Tests.Local/bin/river-audit/seed42`。固定 Earthlike 的生产首轮，报告连续至少 8 条网格边且相邻转角余弦 ≥0.985 的长直路径起点数、经过填洼区的子集、起点地表来源、初始地形排水对照与四档显示等级分布，并导出逐格高程、流向、流量、等级及搬运来源 CSV。起点数含同一路径上的多个起点，不是独立河流条数；初始对照包含全部陆地排水路径，生产统计仅包含已判河路径，不能直接相减作为改善率。显示分级不修改地形、水文或地图存档，已有地图加载后也可分级。
  2026-12-02 的 res4 / seed42 首轮有 44,087 条已判河出边，长直路径起点 1,222 处，其中经过填洼区 372 处（30.4%）；1,121 处起点位于已有地表且当轮没有构造接触。初始地形的全部陆地排水路径也有 3,351 处长直起点，因此规则水路并非仅由新裂带或填洼产生。代码上 `HighlandOps` 的细化侵蚀仅处理山体抬升，高原底座单独平滑后合成；`HydrologyFlowTopology` 取更低邻格中的最低者，在平滑坡面上容易沿离散网格方向延伸。以上支持继续研究坡面沟谷与网格方向偏好，未通过地形消融实验区分二者贡献，也不能据此认定用户截图对应这个种子。四档显示格数分别为 31,329 / 9,710 / 2,767 / 281，分级本身没有改变这些路径。
- 板块受力与断裂诊断：`dotnet run --project tests/World.Tests.Local -- --plate-fracture-audit 4 3 tests/World.Tests.Local/bin/plate-fracture/report.json`。固定 Earthlike/42，记录搬运与拓扑调整前后的归属变化、连通分量、板块面积和边界长度、细连接格数、应力节点数、求解残差、损伤及断裂事件、陆壳体积、各轮耗时、累计分配量和进程峰值工作集。首次轮包含静态几何及角点缓存构建，应与后续轮分别比较；端到端耗时还包含气候、水文等模块，不能将整轮变化全部归因于受力求解。
- 精度不变的性能对照可加 `-c Release` 连续测量至少 6 轮。报告的 `FactsFingerprint` 覆盖板块、高程、月度气候、三层风、洋流、水库存、径流、蒸发和流量，可对照优化前后各轮的原始数据指纹。单轮计时在候选提交后停止，不包含诊断统计及指纹计算。样本及工作缓冲、缓存的生命周期说明见 [逐轮演化性能优化](../../docs/验证-逐轮演化性能优化.md)。
- 批量状态推进对照：`dotnet run -c Release --project tests/World.Tests.Local -- --sculpting-batch-audit 4 6 complete tests/World.Tests.Local/bin/plate-fracture/batch-complete.json`，再将模式改为 `batch`、报告名改为 `batch-deferred.json`。`complete` 每轮生成完整地图，`batch` 仅在最后一轮生成地图；两者按相同参数完整推进状态。报告分别记录每轮耗时、累计分配、峰值工作集和最终事实指纹，指纹计算不计入性能统计。应顺序运行两组，避免并行争用；100 轮耗时需要另行实测。
- 当前物理顺序是本轮水流/湖盆蓄水先结算，再侵蚀沉积与调整最终留存水，最后生成河湖展示。`sculpting` 套件验证首轮使用本轮径流、泥沙排水守恒、来源冻结和取消，以及批量与完整地图一致。新的 res4 对照产物使用 `water-first-complete.json`、`water-first-batch.json`；最终指纹包含实际提交的水库存，不能与旧侵蚀顺序的指纹直接比较。
- 默认用例使用合成网格覆盖气候、构造边界、地形、演化材料守恒及候选帧确定性；慢速的 `production` 套件和旧地质时间 `evolution` 套件默认跳过。
- 旧静态生成对照（真 H3 网格，支持 res2 和 res4）：
  `powershell -ExecutionPolicy Bypass -File tests/verify-world.ps1 -Resolution 2|4`。
  两次独立生成比较网格/地质/地形/气候/水文/索引指纹；宽松物理范围用于拦截明显退化，stage timings 只报告不设门槛。
  GitHub Actions 的 `workflow_dispatch` 可选 res2/res4，并上传 JSON 报告。
- 全链诊断（真 H3 网格，需原生库）：
  `dotnet run --project tests/World.Tests.Local -- --world 4`（打印各场读数与气候耗时）。
- 逐格热力气压响应验收（真 H3 res4、Earthlike seed 42，需原生库）：
  `dotnet run --project tests/World.Tests.Local -- --pressure-response`。
  通过当前生产雕刻入口生成世界，重放真实月温得到的气压，核对生产并行结果逐位一致；只交换正常月温输入中的冷热区域，检查默认粗层平滑和上采样后的降压/升压位置交换，并验证 12 个月三档风切向、有限且有界。再固定海平面等效月温与几何、将海陆分布改成全陆，确认均匀温度及区域冷热两种输入下的最终气压都逐位一致；单独将连续背景交给生产风场求解，检查两半球的信风、西风与极地东风方向。合成网格的均匀温度无海岸定位、温差经度平移、冷热交换、海洋及全陆响应、海岸距离独立性、旧参数兼容、同步增温和长期温差，以及连续背景的南北对称、季节移动、极点光滑性、生产接线和自转风场响应由 `climate` 套件覆盖。自转验证不宣称背景带宽或强度已经完成非地球自转标定。
- 演化会话回归（需 H3 原生库）：`dotnet run --project tests/World.Tests.Local -- --evolve-session`。
  验证失败后保留快照、确认恢复、旧任务取消和播放提交。
- 真实季风风场专项诊断：`dotnet run --project tests/World.Tests.Local -- --monsoon-wind`。
  按当前生产雕刻入口生成 H3 res4 的 Earthlike/42、Pangea/7、Archipelago/123 首轮世界，不修改生产参数。测量 5–50°N/S 海岸，海陆相邻格风矢量平均后投影到共享边中点切平面，使用 DJF/JJA 三个月矢量均值，并按半球确定冬夏。严格条件为两季显示风速均 ≥0.05、转向 ≥120°、冬季离岸分量 >0.02、夏季向岸分量 >0.02；覆盖按真实海岸边长加权。速度是 0–1 显示代理量，不是 m/s，也不验收季风雨。
  输出到 `tests/World.Tests.Local/bin/monsoon/report.json` 和每样本的逐边 CSV（含坐标、海岸朝向、陆块面积、月法向风和季节指标）。诊断同时用相同生产求解器分别重放完整、仅背景、仅区域热力强迫；完整风必须与生产事实逐位一致。`ThermalRequiredShare` 表示完整风达严格条件、仅背景对照不达条件的岸段占全部取样岸长的比例，不能把各自经过非线性饱和的分量风直接相加。
  `python tests/render_monsoon_audit.py`（需要 Pillow）检查 CSV 与 JSON 覆盖一致性，输出 `coverage-and-sensitivity.json` 和 `coastal-reversal.png`。阈值敏感性只提高强度或角度门槛，不对已被静风过滤的样本臆测转向角。诊断退出码 0 表示测量完成及重放一致，不代表普遍季风已验收。
- 固定面积与纬度的陆块破碎化实验：`dotnet run --project tests/World.Tests.Local -- --controlled-monsoon`。
  在 2°、1° 规则球面网格上，逐纬度行严格保持 1/3 格子为陆地、陆地纬度范围为 ±50°，用相同球面面积权重验证陆地面积逐位一致。三组实际连通分量为 1 块大陆、8 块大陆、750 个小岛；陆地全为 +100m，海底全为 −1000m。调用原有 `TemperatureModel → MonthlyClimate`，默认 `ClimateSpec` 不改，使用共同的无洋流冷暖、无湿润降温输入基线；因此是温度—气压—风链的受控干实验，不是完整随机世界或 H3 地形生成验收。
  海岸统计保留原严格门槛，同时单独报告连续的季节风变化量。匹配统计只取 10–40°N/S 的东、西侧海岸，并给每个纬度行和朝向相同权重，排除海岸总长度、纬度与朝向数量的偏置。输出为 `tests/World.Tests.Local/bin/controlled-monsoon/report.json`、逐格温压季幅和逐海岸观测 CSV；`python tests/render_controlled_monsoon.py`（Pillow）生成 `controlled-comparison.png`。
- 热力气压平滑消融：`dotnet run --project tests/World.Tests.Local -- --pressure-smoothing`。
  复用上述精确匹配地形和相同生产月温，对照原有 650km 卷积加细层收尾平滑与完全不平滑的逐格热力气压。纬带参考温度的构造不变。测试从生产正常工作缓冲的 `CoarseAnomaly` 读取卷积前响应；受控网格使用恒等粗层，故保留逐格原值，没有添加生产测试开关或覆盖温度参数。两种处理都交给同一个生产风场求解器。输出 `tests/World.Tests.Local/bin/pressure-smoothing/report.json`，包含区域气压季幅、海岸压力势梯度 P95、跨岸风矢量跳变 P95、显示风速与饱和比例、匹配沿岸季节指标及正常流程重放误差。
- 山带输运诊断（res4，需 H3 原生库）：`dotnet run -c Release --project tests/World.Tests.Local -- --ridge-transport map_exports/ridge_transport_res4_audit`。
  导出单板刚体旋转 0、10、20 Ma 的测量数据与板块坐标高程栅格，附理想山带在同一网格上的采样对照。
- 启用 `WORLD_BUILD_PROFILE=1` 后，`tests/verify.sh` 会显示主场景的轮次耗时与峰值工作集。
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
& $godot --headless --path . res://tests/scenes/MapBrowserLoadCheck.tscn -- userdata/saves/map_20261114_183708_449.wmap
& $godot --headless --path . res://tests/scenes/MapBrowserLoadCheck.tscn -- userdata/saves/__missing_viewer_check__.wmap --expect-failure
& $godot --headless --path . res://tests/scenes/MapBrowserLoadCheck.tscn -- userdata/saves/map_20261114_183708_449.wmap --cancel
& $godot --headless --path . res://tests/scenes/GeographyEvolutionCheck.tscn -- --evo-check
```

`$godot` 为本机 Godot Mono 可执行文件路径；成功加载和取消检查的参数可替换为现有地图相对路径。查看器检查覆盖共用场景、地理与无自然图层组合、重复配置拒绝、交互门禁和失败图层清理；逻辑跑器覆盖内容注入和订阅释放。当前 `verify.sh` 未自动包含独立查看器及浏览加载检查。

地理地图生成可运行 `dotnet run --project tests/World.Tests.Local -c Release -- --suite production`。测试覆盖所有布局、取消、res4 一次生成、地形图像渲染、临时地图库保存与读取，以及文明推进。

原地理演化场景放在 `tests/scenes/GeographyEvolution/`，只参与 Debug 构建。单独验证雕刻和逐轮发布可运行 `dotnet run --project tests/World.Tests.Local -- --sculpting-production`。
