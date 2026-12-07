using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameHelper.Core.Models;
using GameHelper.Desktop.Input;

namespace GameHelper.Desktop;

internal sealed partial class ConsoleModeWindow
{
    private ConsoleGameSettings? gameSettings;
    private enum GameSetting { Hdr, MonitorMode, Ds4Windows, SpeedEnabled, SpeedValue, Adult, Save, Reload, Cancel }
    private GameSetting settingsSelection;
    private string settingsStatus = "";

    private async Task OpenGameSettingsAsync(string key)
    {
        var response = await ConsoleRequestAsync(new() { Operation = GameLibraryOperation.List });
        var row = response.Games.FirstOrDefault(game => string.Equals(game.Config.DataKey, key, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("游戏已从目录移除，请刷新游戏库。");
        gameSettings = new(model.ConsoleClient, row);
        settingsSelection = GameSetting.Hdr; settingsStatus = "";
        overlayKind = ConsoleOverlay.Settings;
    }

    private void HandleSettings(ControllerAction action)
    {
        if (gameSettings is not { } draft) return;
        if (action is ControllerAction.Back or ControllerAction.Menu)
        {
            gameSettings = null; overlayKind = ConsoleOverlay.None; return;
        }
        if (action == ControllerAction.Up && settingsSelection > GameSetting.Hdr) settingsSelection--;
        else if (action == ControllerAction.Down && settingsSelection < GameSetting.Cancel) settingsSelection++;
        else if (action is ControllerAction.Left or ControllerAction.Right or ControllerAction.Confirm)
        {
            if (settingsSelection == GameSetting.Hdr) draft.Hdr = !draft.Hdr;
            else if (settingsSelection == GameSetting.MonitorMode) draft.SwitchMonitorMode = !draft.SwitchMonitorMode;
            else if (settingsSelection == GameSetting.Ds4Windows) draft.UseDs4Windows = !draft.UseDs4Windows;
            else if (settingsSelection == GameSetting.SpeedEnabled) draft.UseSpeed = !draft.UseSpeed;
            else if (settingsSelection == GameSetting.SpeedValue) draft.AdjustSpeed(action == ControllerAction.Left ? -1 : 1);
            else if (settingsSelection == GameSetting.Adult) draft.Adult = !draft.Adult;
            else if (action == ControllerAction.Confirm && settingsSelection == GameSetting.Save)
                _ = RunInteractionAsync(async () =>
                {
                    if (draft.Adult && !draft.SavedAdult && !privateCollection.HasPassword)
                        throw new InvalidOperationException("私人收藏需要密码：请先在桌面游戏库进入私人收藏设置密码，再保存这个标记。");
                    await draft.SaveAsync();
                    gameSettings = null; overlayKind = ConsoleOverlay.None;
                    // Keep a distinct success message: RunInteractionAsync clears its transient status.
                    settingsStatus = ConsoleGameSettings.SavedMessage;
                    await model.RefreshAsync(); Reload();
                });
            else if (action == ControllerAction.Confirm && settingsSelection == GameSetting.Reload)
                _ = RunInteractionAsync(() => OpenGameSettingsAsync(draft.DataKey));
            else if (action == ControllerAction.Confirm && settingsSelection == GameSetting.Cancel)
            { gameSettings = null; overlayKind = ConsoleOverlay.None; }
        }
    }

    private void RenderSettingsOverlay(StackPanel panel)
    {
        if (gameSettings is not { } draft) return;
        ConsoleOverlayVisuals.Header(panel, "游戏自动化设置", $"{draft.Name}\nDS4Windows 与倍速下次启动生效；HDR 在后续自动调度时应用。");
        static string State(bool enabled) => enabled ? "开启" : "关闭";
        (GameSetting Setting, string Label, string Description, string? Value)[] rows =
        [
            (GameSetting.Hdr, "自动 HDR", "用于游戏自动化，与显示器临时 HDR 开关独立", State(draft.Hdr)),
            (GameSetting.MonitorMode, "自动切换显示器预设", "仅适用于全局已绑定、支持 DDC/CI 且当前未开 HDR 的显示器", State(draft.SwitchMonitorMode)),
            (GameSetting.Ds4Windows, "启动 DS4Windows", "在启动游戏前准备手柄配套软件", State(draft.UseDs4Windows)),
            (GameSetting.SpeedEnabled, "游戏倍速", "启用后使用已配置的 Cheat Engine", State(draft.UseSpeed)),
            (GameSetting.SpeedValue, "倍速倍率", "左右调整 0.1× · 范围 0.1–10×", $"{draft.Speed:0.##}×"),
            (GameSetting.Adult, "私人收藏（默认隐藏）", "保存后只在私人收藏展示；普通列表、搜索与最近游玩隐藏", State(draft.Adult)),
            (GameSetting.Save, "保存设置", "应用本页调整，桌面未保存草稿独立保留", null),
            (GameSetting.Reload, "重新载入已保存配置", "放弃本页调整，读取最新设置", null),
            (GameSetting.Cancel, "取消，返回主机模式", "放弃本页尚未保存的调整", null)
        ];
        foreach (var row in rows)
        {
            panel.Children.Add(ConsoleOverlayVisuals.Row(row.Label, row.Description, row.Value, row.Setting == settingsSelection, !actionBusy,
                () => { settingsSelection = row.Setting; HandleSettings(ControllerAction.Confirm); Render(); }, primary: row.Setting == GameSetting.Save));
        }
        panel.Children.Add(ConsoleOverlayVisuals.Notice("关闭 DS4Windows 会在下次启动此游戏前关闭它。"));
        var path = ConsoleModeVisuals.Label($"DS4Windows 路径（在桌面游戏库修改）\n{draft.Ds4WindowsPath}", 15, ConsoleModeVisuals.Secondary);
        path.Margin = new Thickness(2, 14, 2, 2); panel.Children.Add(path);
    }
}
