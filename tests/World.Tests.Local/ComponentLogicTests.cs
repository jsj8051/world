using System;
using System.Collections.Generic;
using World.Application.Components;
using World.Application.MapViewing;
using World.Data;
using World.Data.Generation;
using World.Utils;

namespace World.Tests;

/// <summary>组件控制器的纯逻辑测试：不启引擎、不碰 Godot 控件。</summary>
internal static class ComponentLogicTests
{
	sealed class FakeProfileHost : IProfileLibraryHost
	{
		internal readonly List<ProfileLibraryItem> Items = new();
		internal Guid? Selected;
		internal bool Dirty;
		internal bool RejectSelection;
		internal int Loads, Saves, Renames, Deletes;
		internal string LastName;
		internal bool LastSaveAsNew;
		internal Guid? LastDeleted;

		public IReadOnlyList<ProfileLibraryItem> Profiles => Items;
		public Guid? SelectedProfileId => Selected;
		public bool HasUnappliedChanges => Dirty;
		internal bool AllowDraftSync = true;

		internal int EditorUpdates;
		internal ProfileLibraryController CreateController() => new(this, () => AllowDraftSync, () => EditorUpdates++);

		public bool LoadProfile(Guid id)
		{
			if (RejectSelection) return false;
			Selected = id;
			Loads++;
			return true;
		}

		public void SaveProfile(string name, bool saveAsNew)
		{
			Saves++;
			LastName = name;
			LastSaveAsNew = saveAsNew;
			var profile = new ProfileLibraryItem(Guid.NewGuid(), name);
			Items.Add(profile);
			Selected = profile.Id;
		}

		public void RenameSelectedProfile(string name)
		{
			Renames++;
			LastName = name;
		}

		public void DeleteProfile(Guid id)
		{
			Deletes++;
			LastDeleted = id;
			Items.RemoveAll(profile => profile.Id == id);
			if (Selected == id) Selected = null;
		}
	}

	static ProfileLibraryItem Profile(string name) => new(Guid.NewGuid(), name);

	internal static void EditorFormRoundTrip()
	{
		var controller = new GenerationConfigEditorController();
		var config = new GenerationConfig
		{
			Seed = -7, PlateCount = 12, Layout = ContinentLayout.Archipelago,
			SeaLevel = SeaLevelPreset.High, Relief = TerrainReliefPreset.Rugged,
			Temperature = TemperaturePreset.Cold, Seasonality = SeasonalityPreset.Strong,
			Rainfall = RainfallPreset.Dry,
		};
		GenerationConfig copy = controller.Read(controller.Write(config));
		Program.True(copy.Seed == -7 && copy.PlateCount == 12 && copy.Layout == ContinentLayout.Archipelago
			&& copy.SeaLevel == SeaLevelPreset.High && copy.Relief == TerrainReliefPreset.Rugged
			&& copy.Temperature == TemperaturePreset.Cold && copy.Seasonality == SeasonalityPreset.Strong
			&& copy.Rainfall == RainfallPreset.Dry, "表单往返必须保留全部配置字段");
	}

	internal static void EditorRejectsInvalidSelections()
	{
		var controller = new GenerationConfigEditorController();
		GenerationConfigFormState valid = controller.Write(new GenerationConfig());
		Program.Throws(() => controller.Read(valid with { Layout = 99 }), "非法布局必须被拒绝");
		Program.Throws(() => controller.Read(valid with { PlateCount = 99 }), "越界板块数量必须被拒绝");
	}

	internal static void EditorSuppressesNotificationsWhileLoading()
	{
		var controller = new GenerationConfigEditorController();
		int changes = 0;
		controller.Changed += () => changes++;
		controller.NotifyUserEdit();
		Program.True(changes == 1, "用户改动必须发通知");
		controller.BeginLoad();
		controller.NotifyUserEdit();
		Program.True(changes == 1, "回填控件期间不得发通知");
		controller.EndLoad();
		controller.NotifyUserEdit();
		Program.True(changes == 2, "回填结束后必须恢复通知");
	}

	internal static void EditorRandomSeedIsSeeded()
	{
		int first = RandomSeed.Next(new Random(7));
		int second = RandomSeed.Next(new Random(7));
		Program.True(first == second, "相同种子的随机种子必须一致");
	}

	internal static void ProfileSelectionConfirmationFlow()
	{
		var first = Profile("First");
		var second = Profile("Second");
		var host = new FakeProfileHost();
		host.Items.Add(first);
		host.Items.Add(second);
		host.Selected = first.Id;
		var controller = host.CreateController();
		Program.True(controller.SelectedIndex == 0 && controller.HasSelection, "选中项必须映射到列表下标");

		controller.Select(1);
		Program.True(host.Selected == second.Id && controller.Confirmation == null && host.EditorUpdates == 1, "草稿干净时必须直接载入并回填");

		host.Selected = first.Id;
		host.Dirty = true;
		host.AllowDraftSync = false;
		int refreshes = 0;
		controller.StateChanged += () => refreshes++;
		controller.Select(1);
		Program.True(refreshes == 1 && controller.SelectedIndex == 0, "同步失败后通知列表恢复原选中项");
		Program.True(host.EditorUpdates == 1 && controller.Confirmation == null, "非法草稿不得载入或弹确认");
		host.AllowDraftSync = true;
		controller.Select(1);
		Program.True(controller.Confirmation?.Kind == ProfileConfirmationKind.Load && host.Selected == first.Id,
			"草稿有修改时必须先确认且不改变选中项");
		controller.CancelConfirm();
		Program.True(controller.Confirmation == null && host.Selected == first.Id, "取消确认必须保留原选中");

		controller.Select(1);
		controller.Confirm();
		Program.True(host.Loads == 2 && host.EditorUpdates == 2 && host.Selected == second.Id && controller.Confirmation == null,
			"确认后必须载入最初请求的配置");

		host.Dirty = false;
		host.RejectSelection = true;
		controller.Select(0);
		Program.True(host.Selected == second.Id && controller.Confirmation == null && host.Loads == 2 && host.EditorUpdates == 2,
			"宿主拒绝选择时不得载入或创建确认操作");
		controller.Select(-1);
		controller.Select(host.Items.Count);
		Program.True(host.Selected == second.Id && host.Loads == 2 && host.EditorUpdates == 2,
			"非法列表下标不得执行档案操作");
	}

	internal static void ProfileNameDialogRoutesOperations()
	{
		var first = Profile("First");
		var host = new FakeProfileHost();
		host.Items.Add(first);
		host.Selected = first.Id;
		var controller = host.CreateController();

		controller.RequestSave();
		Program.True(controller.NameDialog?.Title == "保存配置" && controller.NameDialog?.InitialName == "First",
			"保存对话框必须预填选中配置名");
		controller.SubmitName("Copy");
		Program.True(host.Saves == 1 && host.LastName == "Copy" && !host.LastSaveAsNew, "保存必须按覆盖提交");

		controller.RequestSaveAs();
		Program.True(controller.NameDialog?.Title == "另存配置", "另存对话框标题必须正确");
		controller.SubmitName("Copy2");
		Program.True(host.Saves == 2 && host.LastSaveAsNew, "另存必须以新档案提交");

		controller.RequestRename();
		Program.True(controller.NameDialog?.Title == "重命名配置", "重命名对话框标题必须正确");
		controller.SubmitName("Renamed");
		Program.True(host.Renames == 1 && host.LastName == "Renamed", "重命名必须交给宿主");

		controller.RequestSave();
		controller.CancelName();
		Program.True(controller.NameDialog == null && host.Saves == 2, "取消命名对话框不得提交");

		host.AllowDraftSync = false;
		controller.RequestSave();
		Program.True(controller.NameDialog == null && host.Saves == 2, "草稿非法时不得打开命名对话框");
	}

	internal static void ProfileDeleteConfirmationFlow()
	{
		var profile = Profile("Doomed");
		var host = new FakeProfileHost();
		host.Items.Add(profile);
		host.Selected = profile.Id;
		var controller = host.CreateController();

		controller.RequestDelete();
		Program.True(controller.Confirmation?.Kind == ProfileConfirmationKind.Delete, "删除必须先确认");
		controller.Confirm();
		Program.True(host.Deletes == 1 && host.LastDeleted == profile.Id && controller.Confirmation == null,
			"确认后必须删除选中的配置");

		controller.RequestDelete();
		Program.True(controller.Confirmation == null, "无选中项不得删除");
	}

	internal static void EvolutionPanelGating()
	{
		EvolutionPanelControls paused = EvolutionPanelController.Describe(EvolutionControlStatus.Paused, false);
		Program.True(paused.PlayEnabled && !paused.PauseEnabled && paused.StepEnabled && paused.StepText == "单轮"
			&& paused.JumpEnabled && paused.SeekEditable && paused.StatusText == "暂停" && !paused.StatusIsError,
			"暂停态必须可播放、可单步、可跳转");

		EvolutionPanelControls playing = EvolutionPanelController.Describe(EvolutionControlStatus.Playing, false);
		Program.True(!playing.PlayEnabled && playing.PauseEnabled && !playing.StepEnabled && playing.JumpEnabled,
			"播放态必须只能暂停或跳转");

		EvolutionPanelControls seeking = EvolutionPanelController.Describe(EvolutionControlStatus.Seeking, false);
		Program.True(seeking.PauseEnabled && !seeking.PlayEnabled && !seeking.StepEnabled && !seeking.JumpEnabled,
			"可中断快进期间只允许暂停");

		EvolutionPanelControls faulted = EvolutionPanelController.Describe(EvolutionControlStatus.Faulted, false);
		Program.True(!faulted.PlayEnabled && !faulted.PauseEnabled && faulted.StepEnabled && faulted.StepText == "恢复"
			&& !faulted.JumpEnabled && faulted.StatusIsError, "故障态必须显示错误并只允许恢复");

		EvolutionPanelControls busy = EvolutionPanelController.Describe(EvolutionControlStatus.Playing, true);
		Program.True(!busy.PlayEnabled && busy.PauseEnabled && !busy.StepEnabled && !busy.JumpEnabled
			&& busy.StatusText.Contains("正在计算"), "计算中必须禁用会并发提交的操作");
	}

	internal static void EvolutionPanelParsingAndSpeeds()
	{
		Program.True(EvolutionPanelController.TryParseSeekTarget("10", out long whole) && whole == 10,
			"整数轮号必须可解析");
		Program.True(!EvolutionPanelController.TryParseSeekTarget("1.5", out _), "小数轮号必须拒绝");
		Program.True(!EvolutionPanelController.TryParseSeekTarget("-1", out _), "负轮号必须拒绝");
		Program.True(!EvolutionPanelController.TryParseSeekTarget("abc", out _), "非数字必须拒绝");
		Program.True(!EvolutionPanelController.TryParseSeekTarget("NaN", out _), "非有限值必须拒绝");

		Program.True(EvolutionPanelController.RoundsPerSecond(0) == 1
			&& EvolutionPanelController.RoundsPerSecond(1) == 2
			&& EvolutionPanelController.RoundsPerSecond(2) == 4
			&& EvolutionPanelController.RoundsPerSecond(-1) == 1
			&& EvolutionPanelController.RoundsPerSecond(99) == 4, "播放选项必须映射到轮每秒");
	}

	internal static void CellInfoCardFormatting()
	{
		var cell = new PickedCell
		{
			CellId = 0x2A, LatDeg = -12.34f, LngDeg = 56.78f, Environment = new CellEnvironment { Elevation = ElevationLevel.Lowland },
			IsLand = true, LandFraction = 0.5f, DistToCoast = 3, DistToLand = 4,
		};
		MapSelectionContent plain = CellInfoCardController.DescribeSelection(cell, null);
		Program.True(plain.Summary.Contains("12.3°S") && plain.Summary.Contains("56.8°E")
			&& !plain.Summary.Contains(" m") && plain.Summary.Contains("低地") && plain.Summary.Contains("陆地"),
			"摘要必须包含坐标、海拔档位与海陆");
		Program.True(plain.Details.Length == 0 && plain.ExpandedDetails.Length == 0,
			"基础摘要不应产生额外详情");
	}
}
