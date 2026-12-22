using System;
using World.Data.Configuration;

namespace World.Application.Configuration;

/// <summary>编辑、应用与重置各自保持独立副本。重置草稿不影响已应用值。</summary>
internal sealed class ConfigurationDraft<TConfig> where TConfig : ProfileSettings, new()
{
	TConfig _draft = new();
	TConfig _applied;

	internal ConfigurationDraft() => Apply();

	internal TConfig Draft => _draft with { };
	internal TConfig Applied => _applied with { };
	internal bool HasUnappliedChanges => _draft != _applied;

	internal void Edit(TConfig config)
	{
		ArgumentNullException.ThrowIfNull(config);
		config.Validate();
		_draft = config with { };
	}

	internal void Apply()
	{
		_draft.Validate();
		_applied = Draft;
	}

	internal void ResetDraft() => Edit(new TConfig());

	internal TConfig GetApplied()
	{
		if (HasUnappliedChanges)
			throw new InvalidOperationException("存在未应用的修改，请先点击应用。");
		return Applied;
	}
}
