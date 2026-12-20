using System;
using World.Data;
using World.Data.Civilization;

namespace World.Application.Civilization;

/// <summary>一次原子发布的结果。首轮准备完毕前没有快照。</summary>
internal sealed record CivilizationFrame(CivilizationSnapshot Snapshot, EvolutionControlStatus Status, string Error = null);

/// <summary>宿主只交出命令入口和只读帧来源，两者都不提供推进、查询模拟或释放会话的能力。</summary>
internal sealed record CivilizationConnection(Action<CivilizationCommand> Post, Func<CivilizationFrame> ReadLatest);
