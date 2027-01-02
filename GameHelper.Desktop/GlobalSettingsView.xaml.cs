using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameHelper.Core.Abstractions;
using GameHelper.Core.Models;
using Microsoft.Win32;

namespace GameHelper.Desktop;

public partial class GlobalSettingsView : UserControl
{
    private IGameLibrary? _library;
    private bool _busy;
    private GlobalSettingsViewModel? Draft => DataContext as GlobalSettingsViewModel;
    public GlobalSettingsView()
    {
        InitializeComponent();
        MonitorTypes.ItemsSource = Enum.GetValues<ProcessMonitorType>();
        SyncMethods.ItemsSource = new[] { "git", "api" };
    }
    public void Connect(IGameLibrary library) => _library = library;
    /// <summary>Outcome of the last action, shown next to the save button in the window's settings bar.</summary>
    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(nameof(Message), typeof(string), typeof(GlobalSettingsView), new PropertyMetadata(string.Empty));
    public string? Message { get => (string?)GetValue(MessageProperty); set => SetValue(MessageProperty, value); }
    public Task EnsureLoadedAsync() => Draft is null ? LoadAsync() : Task.CompletedTask;
    private async Task<GameLibraryResponse> SendAsync(GameLibraryOperation operation, UpdateAppSettingsRequest? settings = null)
    {
        var response = await _library!.ExecuteAsync(new GameLibraryRequest { Operation = operation, Settings = settings });
        if (!response.Success) throw new InvalidOperationException(response.Error ?? "操作失败，请重试。");
        return response;
    }
    private async Task RunAsync(Func<Task> action)
    {
        if (_busy || _library is null) return;
        _busy = true; Form.IsEnabled = false;
        try { await action(); }
        catch (Exception ex) { Message = ex.Message; }
        finally { _busy = false; Form.IsEnabled = Draft is not null; }
    }
    public Task LoadAsync() => RunAsync(async () =>
    {
        var response = await SendAsync(GameLibraryOperation.GetSettings);
        Apply(response.Settings ?? throw new InvalidOperationException("运行时没有返回设置，请更新后重试。"));
        Message = "已载入全局设置。";
        await ShowSyncAsync(GameLibraryOperation.SyncStatus);
    });
    private void Apply(AppSettingsSnapshot settings)
    {
        DataContext = new GlobalSettingsViewModel(settings);
        Token.Password = settings.SyncSettings?.Token ?? string.Empty;
        ReportApiKey.Password = settings.Report?.Llm?.ApiKey ?? string.Empty;
        UpdateRecipeSummary();
    }
    private void UpdateRecipeSummary() => Recipes.Text = Draft?.MonitorBindingStatus ?? "";
    private static bool HasInvalidInput(DependencyObject parent)
    {
        if (Validation.GetHasError(parent)) return true;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (HasInvalidInput(VisualTreeHelper.GetChild(parent, i))) return true;
        return false;
    }
    internal async Task SaveAsync()
    {
        if (Draft is null) return;
        if (HasInvalidInput(Form)) { Message = "请修正无效的数字输入后保存。"; return; }
        await RunAsync(async () =>
        {
            var request = Draft.ToRequest(); request.SyncSettings!.Token = string.IsNullOrEmpty(Token.Password) ? null : Token.Password;
            request.Report = Draft.BuildReportSettings(ReportApiKey.Password);
            var response = await SendAsync(GameLibraryOperation.UpdateSettings, request);
            var settings = response.Settings!; Apply(settings);
            Message = "全局设置已保存。" + (settings.RestartRequired.Count > 0 ? "监控方式等启动项需重启后台后生效。" : "") + settings.ApplyWarning;
        });
    }
    private void OnChooseCe(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "选择 Cheat Engine", Filter = "程序|*.exe", CheckFileExists = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true && Draft is not null)
        { Draft.CheatEnginePath = dialog.FileName; CePath.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget(); }
    }
    private void OnRecord(object sender, RoutedEventArgs e)
    {
        if (Draft is null || _library is null) return;
        try
        {
            var dialog = new DdcRecordingWindow(_library, Draft.RequireMonitorDevice()) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() != true) return;
            Draft.BindMonitorRecipes(dialog.GamePresets, dialog.ComfortPresets, replace: true);
            UpdateRecipeSummary(); Message = "已将录制配方绑定到所选设备的草稿，点击保存后生效。";
        }
        catch (InvalidOperationException ex) { Message = ex.Message; }
    }
    private void OnBindLegacy(object sender, RoutedEventArgs e)
    {
        if (Draft is null) return;
        try
        {
            Draft.BindMonitorRecipes(Draft.MonitorMode.GamePresets, Draft.MonitorMode.ComfortPresets, replace: false);
            UpdateRecipeSummary(); Message = "旧配方已绑定到所选设备的草稿，请确认设备与配方对应后保存。";
        }
        catch (InvalidOperationException ex) { Message = ex.Message; }
    }
    private void OnRemoveMonitorProfile(object sender, RoutedEventArgs e)
    {
        if (Draft is null || sender is not FrameworkElement { DataContext: MonitorModeProfileChoice choice }) return;
        Draft.RemoveMonitorProfile(choice.Profile); UpdateRecipeSummary(); Message = "已从草稿解除此设备的预设绑定，保存后生效。";
    }
    private async Task ShowSyncAsync(GameLibraryOperation operation)
    {
        var response = await SendAsync(operation);
        var state = response.SyncStatus;
        SyncState.Text = state is null ? "暂无同步状态。" :
            $"{state.Repo} · {(state.Enabled ? "同步已启用" : "同步未启用")}\n" +
            $"上次成功：{(state.LastSuccessUtc == default ? "尚未推送" : state.LastSuccessUtc.ToLocalTime().ToString("g"))}\n" +
            (state.ConfigError ?? state.LastError ?? (state.HasPendingData ? "有待推送数据。" : "当前没有待推送数据。"));
        if (operation != GameLibraryOperation.SyncStatus) Message = response.Message;
    }
    private async void OnSyncStatus(object sender, RoutedEventArgs e) => await RunAsync(() => ShowSyncAsync(GameLibraryOperation.SyncStatus));
    private async void OnSyncValidate(object sender, RoutedEventArgs e) => await RunAsync(() => ShowSyncAsync(GameLibraryOperation.SyncValidate));
    private async void OnSyncPush(object sender, RoutedEventArgs e) => await RunAsync(() => ShowSyncAsync(GameLibraryOperation.SyncPush));
}
