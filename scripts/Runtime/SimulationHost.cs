using Godot;
using World.Application.Civilization;
using World.Data.Civilization;
using World.Logic;

namespace World.Runtime;

/// <summary>只管理会话生命周期。退出到主菜单、换局或退出游戏时关闭原会话。</summary>
public partial class SimulationHost : Node
{
	CivilizationSession _active;

	internal static SimulationHost From(Node node) => node.GetNode<SimulationHost>("/root/SimulationHost");

	internal CivilizationConnection StartCivilization(IWorldFactsSource world, CivilizationConfig config)
	{
		EndSession();
		_active = new CivilizationSession(world, config);
		return _active.Connection;
	}

	internal void EndSession()
	{
		_active?.Dispose();
		_active = null;
	}

	public override void _ExitTree() => EndSession();
}
