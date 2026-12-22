using System;
using System.Collections.Generic;

namespace World.Application.Components;

/// <summary>配置库只读列表和草稿状态，通过页面控制器执行档案操作。</summary>
internal interface IProfileLibraryHost
{
	IReadOnlyList<ProfileLibraryItem> Profiles { get; }
	Guid? SelectedProfileId { get; }
	bool HasUnappliedChanges { get; }

	bool LoadProfile(Guid id);
	void SaveProfile(string name, bool saveAsNew);
	void RenameSelectedProfile(string name);
	void DeleteProfile(Guid id);
}
