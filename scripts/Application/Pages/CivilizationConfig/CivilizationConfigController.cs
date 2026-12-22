using World.Application.Configuration;
using World.Data.Civilization;
using World.Utils;

namespace World.Application.Pages;

internal sealed class CivilizationConfigController(ConfigurationSession<CivilizationConfig> session)
	: ConfigurationPageController<CivilizationConfig>(session, "文明配置已应用，仅本次运行有效。", "已载入配置，请应用后使用。")
{
	internal CivilizationConfig Applied => Session.Applied;
	internal bool EditSeed(int seed) => Run(() => Session.Edit(new CivilizationConfig { Seed = seed }), string.Empty);
	internal void RandomizeSeed() => EditSeed(RandomSeed.Next());
}
