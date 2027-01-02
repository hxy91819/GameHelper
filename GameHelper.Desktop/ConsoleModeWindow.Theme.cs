using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using GameHelper.Desktop.Input;

namespace GameHelper.Desktop;

internal sealed partial class ConsoleModeWindow
{
    // Console mode always uses a dark surface, even when the desktop library is light.
    internal static void ConfigureTheme(ResourceDictionary resources)
    {
        resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("/GameHelper.Desktop;component/Themes/Dark.xaml", UriKind.Relative)));
        resources[typeof(Button)] = ConsoleModeVisuals.ButtonStyle();
        resources["TextPrimary"] = ConsoleModeVisuals.Text;
        resources["Muted"] = ConsoleModeVisuals.Secondary;
    }

    private readonly List<Button> tabButtons = [];
    private readonly TextBlock selectionSummary = ConsoleModeVisuals.Label("", 20, ConsoleModeVisuals.Text);
    private readonly TextBlock selectionPlan = ConsoleModeVisuals.Label("", 16, ConsoleModeVisuals.Secondary);
    private readonly TextBlock detailTitle = ConsoleModeVisuals.Label("", 40);
    private readonly TextBlock detailSummary = ConsoleModeVisuals.Label("", 19);
    private readonly TextBlock detailController = ConsoleModeVisuals.Label("", 18);
    private readonly TextBlock detailSettings = ConsoleModeVisuals.Label("", 18);
    private readonly TextBlock catalogState = ConsoleModeVisuals.Label("", 16, ConsoleModeVisuals.Secondary);
    private readonly TextBlock clock = ConsoleModeVisuals.Label("", 20);
    private readonly TextBlock emptyState = ConsoleModeVisuals.Label("", 24);
    private readonly Image backdrop = new() { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly Grid presentation = new();
    private readonly Grid contentBody = new();
    private readonly Grid home = new();
    private readonly StackPanel hero = new() { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel heroActions = new() { Orientation = Orientation.Horizontal };
    private readonly Grid detailGrid = new();
    private readonly StackPanel detailBody = new();
    private readonly Button heroLaunchButton = new() { FontWeight = FontWeights.SemiBold, Focusable = false };
    private readonly ControllerHintBar previousTabHint = new() { FontSize = 14, Margin = new Thickness(0, 6, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly ControllerHintBar nextTabHint = new() { FontSize = 14, VerticalAlignment = VerticalAlignment.Center };

    private static Border Shade(Point from, Point to, params (byte Alpha, double Offset)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = from, EndPoint = to };
        foreach (var (alpha, offset) in stops) brush.GradientStops.Add(new(Color.FromArgb(alpha, 11, 12, 15), offset));
        brush.Freeze();
        return new() { Background = brush, IsHitTestVisible = false };
    }

    private void BuildPresentation()
    {
        Background = ConsoleModeVisuals.Surface; Foreground = ConsoleModeVisuals.Text;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"); UseLayoutRounding = true;
        var scene = new Grid { ClipToBounds = true }; Content = scene;
        // The selected game fills the screen; two shades keep the text side and the shelf side readable over any art.
        scene.Children.Add(backdrop);
        scene.Children.Add(Shade(new(0, 0), new(1, 0), (240, 0), (190, .38), (40, .8), (20, 1)));
        scene.Children.Add(Shade(new(0, 0), new(0, 1), (150, 0), (20, .2), (70, .45), (235, .74), (250, 1)));
        presentation.RowDefinitions.Add(new() { Height = GridLength.Auto });
        presentation.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        presentation.RowDefinitions.Add(new() { Height = GridLength.Auto });
        scene.Children.Add(presentation);
        presentation.Children.Add(BuildHeader());
        Grid.SetRow(contentBody, 1); presentation.Children.Add(contentBody);
        contentBody.Children.Add(home); contentBody.Children.Add(details);
        home.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) }); home.RowDefinitions.Add(new() { Height = GridLength.Auto });
        heading.FontWeight = FontWeights.SemiBold; heading.TextWrapping = TextWrapping.Wrap; heading.TextTrimming = TextTrimming.CharacterEllipsis;
        hero.Children.Add(heading);
        selectionSummary.Margin = new Thickness(0, 8, 0, 0); hero.Children.Add(selectionSummary);
        selectionPlan.Margin = new Thickness(0, 4, 0, 0); hero.Children.Add(selectionPlan);
        heroLaunchButton.Background = ConsoleModeVisuals.Accent; heroLaunchButton.Foreground = ConsoleModeVisuals.Surface; heroLaunchButton.BorderBrush = ConsoleModeVisuals.Accent;
        heroLaunchButton.Padding = new Thickness(30, 12, 30, 12); heroLaunchButton.Click += (_, _) => Handle(ControllerAction.Confirm);
        var openDetails = new Button { Content = "详情", Focusable = false, Margin = new Thickness(12, 0, 0, 0), Background = ConsoleModeVisuals.Glass }; openDetails.Click += (_, _) => Handle(ControllerAction.Up);
        var openSettings = new Button { Content = "设置", Focusable = false, Margin = new Thickness(12, 0, 0, 0), Background = ConsoleModeVisuals.Glass }; openSettings.Click += (_, _) => Handle(ControllerAction.Auxiliary);
        heroActions.Children.Add(heroLaunchButton); heroActions.Children.Add(openDetails); heroActions.Children.Add(openSettings);
        hero.Children.Add(heroActions); home.Children.Add(hero);
        Grid.SetRow(shelf, 1); home.Children.Add(shelf);
        emptyState.HorizontalAlignment = HorizontalAlignment.Left; emptyState.VerticalAlignment = VerticalAlignment.Center; contentBody.Children.Add(emptyState);
        ConfigureShelf(shelf); shelf.Margin = new Thickness(-ShelfInset, 0, -ShelfInset, 0); shelf.SelectionChanged += (_, _) => UpdatePresentation();
        shelf.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && e.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(shelf, source) is ListBoxItem { IsSelected: true })
                Handle(ControllerAction.Confirm);
        };
        BuildDetails();
        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        status.FontSize = 15; status.Foreground = ConsoleModeVisuals.Secondary; status.TextTrimming = TextTrimming.CharacterEllipsis; status.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(status, Dock.Top); footer.Children.Add(status);
        globalHelp.Foreground = ConsoleModeVisuals.Secondary; DockPanel.SetDock(globalHelp, Dock.Right); footer.Children.Add(globalHelp);
        help.Foreground = ConsoleModeVisuals.Text; footer.Children.Add(help);
        Grid.SetRow(footer, 2); presentation.Children.Add(footer);
        scene.Children.Add(launchOverlay); scene.Children.Add(actionOverlay);
        KeyboardNavigation.SetTabNavigation(actionOverlay, KeyboardNavigationMode.Cycle);
        launchOverlay.Background = ConsoleModeVisuals.Brush("#E60B0C0F");
        SizeChanged += (_, _) => UpdatePresentationGeometry();
    }

    private UIElement BuildHeader()
    {
        var header = new Grid(); header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        var logoResources = (ResourceDictionary)Application.LoadComponent(new Uri("/GameHelper.Desktop;component/Assets/Brand.xaml", UriKind.Relative));
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new System.Windows.Rect(0, 0, 64, 64))));
        drawing.Children.Add(new GeometryDrawing(ConsoleModeVisuals.Text, null, (Geometry)logoResources["BrandGlyph"]));
        drawing.Children.Add(new GeometryDrawing(ConsoleModeVisuals.Brush("#AC94D7"), null, (Geometry)logoResources["BrandPlay"]));
        tabs.Children.Add(new Image { Source = new DrawingImage(drawing), Width = 32, Height = 32, Margin = new Thickness(0, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center });
        tabs.Children.Add(previousTabHint);
        string[] names = ["全部游戏", "最近游玩", "未通关", "支持手柄", "私人收藏"];
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var button = new Button { Content = names[i], FontSize = 18, Padding = new Thickness(14, 7, 14, 7), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Focusable = false };
            button.Click += (_, _) => OpenCollection(index); tabButtons.Add(button);
            // The shoulder buttons cycle the first four; the private collection sits apart because it is locked.
            if (i == 4) { nextTabHint.Margin = new Thickness(8, 6, 0, 0); tabs.Children.Add(nextTabHint); }
            tabs.Children.Add(button);
        }
        header.Children.Add(tabs);
        var side = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var search = new Button { Content = "搜索", FontSize = 18, Padding = new Thickness(14, 7, 14, 7), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Focusable = false };
        search.Click += (_, _) => OpenKeyboard(false); side.Children.Add(search);
        catalogState.Margin = new Thickness(14, 0, 18, 0); catalogState.VerticalAlignment = VerticalAlignment.Center; side.Children.Add(catalogState);
        clock.VerticalAlignment = VerticalAlignment.Center; clock.FontFamily = new FontFamily("Bahnschrift, Segoe UI"); side.Children.Add(clock);
        Grid.SetColumn(side, 1); header.Children.Add(side);
        return header;
    }

    private void BuildDetails()
    {
        details.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        details.RowDefinitions.Add(new() { Height = GridLength.Auto });
        details.Children.Add(new ScrollViewer { Content = detailGrid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        detailGrid.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); detailGrid.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        detailGrid.VerticalAlignment = VerticalAlignment.Center;
        detailPoster.Radius = 8; detailPoster.VerticalAlignment = VerticalAlignment.Top; detailGrid.Children.Add(detailPoster);
        Grid.SetColumn(detailBody, 1); detailBody.MaxWidth = 720; detailBody.HorizontalAlignment = HorizontalAlignment.Left; detailGrid.Children.Add(detailBody);
        detailTitle.FontWeight = FontWeights.SemiBold; detailBody.Children.Add(detailTitle);
        detailSummary.Margin = new Thickness(0, 10, 0, 0); detailSummary.LineHeight = 30; detailBody.Children.Add(detailSummary);
        void Section(string title, params FrameworkElement[] content)
        {
            var label = ConsoleModeVisuals.Label(title, 16, ConsoleModeVisuals.Secondary); label.Margin = new Thickness(0, 22, 0, 4); detailBody.Children.Add(label);
            foreach (var element in content) detailBody.Children.Add(element);
        }
        Section("手柄", detailController);
        detailSettingsHint.Margin = new Thickness(0, 8, 0, 0); Section("启动时", detailSettings, detailSettingsHint);
        info.FontSize = 16; info.Foreground = ConsoleModeVisuals.Secondary; info.Margin = new Thickness(0, 14, 0, 0); detailBody.Children.Add(info);
        var actions = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) }; Grid.SetRow(actions, 1); details.Children.Add(actions);
        detailLaunchButton.FontSize = 20; detailLaunchButton.FontWeight = FontWeights.SemiBold; detailLaunchButton.Background = ConsoleModeVisuals.Accent; detailLaunchButton.Foreground = ConsoleModeVisuals.Surface;
        detailLaunchButton.Padding = new Thickness(30, 12, 30, 12); detailLaunchButton.Margin = new Thickness(0, 0, 12, 10); detailLaunchButton.Click += (_, _) => Handle(ControllerAction.Confirm); actions.Children.Add(detailLaunchButton);
        var settingsButton = new Button { Content = settingsButtonHint, Background = ConsoleModeVisuals.Glass, Margin = new Thickness(0, 0, 12, 10) };
        settingsButton.Click += (_, _) => Handle(ControllerAction.Auxiliary); actions.Children.Add(settingsButton);
        stopButton.Content = "结束游戏…"; stopButton.FontSize = 18; stopButton.Background = ConsoleModeVisuals.Glass; stopButton.Margin = new Thickness(0, 0, 12, 10); stopButton.Click += (_, _) => ConfirmStop(); actions.Children.Add(stopButton);
        var back = new Button { Content = "返回", Background = ConsoleModeVisuals.Glass, Margin = new Thickness(0, 0, 0, 10) }; back.Click += (_, _) => Handle(ControllerAction.Back); actions.Children.Add(back);
    }

    private void UpdatePresentationGeometry()
    {
        if (presentation.Children.Count == 0 || ActualHeight <= 0) return;
        var compact = ActualWidth < 1100 || ActualHeight < 760;
        // Ten-foot type: everything that matters grows with the screen instead of leaving a television half empty.
        var scale = Math.Clamp(ActualHeight / 900, .8, 1.35);
        presentation.Margin = compact ? new Thickness(28, 18, 28, 14) : new Thickness(56, 30, 56, 24);
        heading.FontSize = Math.Round(54 * scale); heading.MaxHeight = heading.FontSize * 2.8; hero.MaxWidth = Math.Min(900 * scale, ActualWidth * .72);
        hero.Margin = new Thickness(0, 12, 0, 18 * scale);
        selectionSummary.FontSize = Math.Round(20 * scale); selectionPlan.FontSize = Math.Round(16 * scale);
        heroActions.Margin = new Thickness(0, 18 * scale, 0, 0);
        heroLaunchButton.FontSize = Math.Round(20 * scale);
        help.FontSize = compact ? 14 : 16;
        if (input is not null) UpdateHelp();
        shelf.Height = Math.Clamp(ActualHeight * .34, 190, 380);
        var posterHeight = ShelfPosterHeight(shelf.Height);
        if (!Equals(shelf.Tag, posterHeight)) shelf.Tag = posterHeight;
        detailPoster.Width = compact ? 180 : Math.Round(240 * scale); detailPoster.Height = detailPoster.Width * 1.5;
        detailBody.Margin = new Thickness(compact ? 24 : 44, 0, 0, 12); detailTitle.FontSize = Math.Round(40 * scale);
    }

    private void ShowBackdrop(ImageSource? artwork)
    {
        if (ReferenceEquals(backdrop.Source, artwork)) return;
        backdrop.Source = artwork;
        if (artwork is null || !IsLoaded || !SystemParameters.ClientAreaAnimation) return;
        backdrop.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(.25, 1, TimeSpan.FromMilliseconds(260)));
    }

    private void UpdatePresentation()
    {
        clock.Text = DateTime.Now.ToString("HH:mm");
        catalogState.Text = model.Connected ? $"{shelf.Items.Count} 款" : "正在连接监控…";
        heading.Text = Selected?.Name ?? (query.Length > 0 ? "没有找到" : "");
        selectionSummary.Text = Selected is { } game ? (game.IsRunning ? game.RunningSessionLine : game.PlaySummary) + "  ·  " + game.ConsoleControllerLabel : "";
        selectionPlan.Text = Selected?.LaunchHint ?? "";
        heroLaunchButton.Content = Selected?.IsRunning == true ? "回到游戏" : Selected?.Minutes > 0 ? "▶  继续玩" : "▶  开始玩";
        home.Visibility = detail || Selected is null ? Visibility.Collapsed : Visibility.Visible;
        ShowBackdrop(Selected?.BannerArtwork ?? Selected?.DetailArtwork);
        for (var i = 0; i < tabButtons.Count; i++)
        {
            tabButtons[i].Background = i == tab ? ConsoleModeVisuals.Glass : Brushes.Transparent;
            tabButtons[i].FontWeight = i == tab ? FontWeights.SemiBold : FontWeights.Normal;
            tabButtons[i].Foreground = i == tab ? ConsoleModeVisuals.Text : ConsoleModeVisuals.Secondary;
        }
        emptyState.Visibility = !detail && shelf.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        emptyState.Text = query.Length > 0 ? $"没有找到“{query}”\n按搜索键换个关键词"
            : !model.ConsoleGames.Any() ? "游戏库还没有内容\n返回桌面游戏库，添加你的第一款游戏"
            : !model.ConsoleCollectionGames(tab == 4).Any() ? (tab == 4 ? "私人收藏暂无可显示的游戏\n在游戏设置中标记并保存" : "普通游戏库暂无可显示的游戏\n可检查安装位置，或进入已标记的私人收藏")
            : "这个分类暂时没有游戏\n切换分类试试";
        UpdatePresentationGeometry();
    }

    private const double ShelfInset = 12;
    /// <summary>Leaves room for the lifted, slightly enlarged selection above and below the row.</summary>
    internal static double ShelfPosterHeight(double viewportHeight) => Math.Clamp(viewportHeight - 44, 130, 340);

    private static T? FindVisual<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (FindVisual<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private sealed class BadgeConverter(bool shownWhen) : IValueConverter
    {
        public object Convert(object? value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => value is bool actual && actual == shownWhen ? Visibility.Visible : Visibility.Collapsed;
        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
    }

    private sealed class PosterWidthConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => value is double height ? height * 2 / 3 : 220d;
        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
    }

    internal static void ConfigureShelf(ListBox shelf)
    {
        shelf.Tag = 310d;
        shelf.Padding = new Thickness(0);
        shelf.Background = Brushes.Transparent; shelf.BorderThickness = new Thickness(0); shelf.Foreground = Brushes.White; shelf.FocusVisualStyle = null;
        var chrome = new FrameworkElementFactory(typeof(Border)) { Name = "CardChrome" };
        chrome.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        chrome.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        chrome.SetValue(Border.BorderThicknessProperty, new Thickness(3)); chrome.SetValue(Border.PaddingProperty, new Thickness(3));
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        chrome.SetValue(UIElement.RenderTransformOriginProperty, new Point(.5, 1));
        chrome.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = chrome };
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BorderBrushProperty, ConsoleModeVisuals.Text, "CardChrome"));
        selected.Setters.Add(new Setter(UIElement.RenderTransformProperty, new ScaleTransform(1.05, 1.05), "CardChrome"));
        template.Triggers.Add(selected);
        var itemStyle = new Style(typeof(ListBoxItem));
        itemStyle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top));
        itemStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0)));
        itemStyle.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
        itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));
        itemStyle.Setters.Add(new Setter(System.Windows.Automation.AutomationProperties.NameProperty, new Binding("Name")));
        itemStyle.Setters.Add(new Setter(Control.TemplateProperty, template));
        shelf.ItemContainerStyle = itemStyle;
        shelf.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        shelf.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        var panel = new FrameworkElementFactory(typeof(StackPanel)); panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        // The scroll viewport clips, so the room for the enlarged selection belongs to the row itself.
        panel.SetValue(FrameworkElement.MarginProperty, new Thickness(ShelfInset, 20, ShelfInset, 0)); shelf.ItemsPanel = new ItemsPanelTemplate(panel);
        shelf.ItemTemplate = new DataTemplate { VisualTree = Card() };
    }

    /// <summary>The selected game's name and facts live in the hero, so a card is only its cover and what the cover cannot say.</summary>
    private static FrameworkElementFactory Card()
    {
        static Binding PosterHeight(IValueConverter? converter = null) => new("Tag") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListBox), 1), Converter = converter };
        var card = new FrameworkElementFactory(typeof(Grid));
        card.SetBinding(FrameworkElement.WidthProperty, PosterHeight(new PosterWidthConverter())); card.SetBinding(FrameworkElement.HeightProperty, PosterHeight());
        var image = new FrameworkElementFactory(typeof(GamePosterTile));
        image.SetValue(GamePosterTile.RadiusProperty, 6d); image.SetBinding(GamePosterTile.ArtworkProperty, new Binding("CoverArtwork")); image.SetBinding(GamePosterTile.LabelProperty, new Binding("Initial"));
        card.AppendChild(image);
        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new Binding("Name")); title.SetValue(TextBlock.FontSizeProperty, 16d); title.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis); title.SetValue(FrameworkElement.MaxHeightProperty, 66d);
        title.SetValue(FrameworkElement.MarginProperty, new Thickness(12)); title.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        var untitled = new Style(typeof(TextBlock));
        untitled.Setters.Add(new Setter(TextBlock.ForegroundProperty, ConsoleModeVisuals.Text)); untitled.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        var noCover = new DataTrigger { Binding = new Binding("CoverArtwork"), Value = null }; noCover.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible)); untitled.Triggers.Add(noCover);
        title.SetValue(FrameworkElement.StyleProperty, untitled); card.AppendChild(title);
        card.AppendChild(Badge("正在玩", "IsRunning", true, ConsoleModeVisuals.Brush("#17352A"), ConsoleModeVisuals.Brush("#A9ECC5")));
        // Only the player's own mark counts: a title Steam has not rated may still work with a controller.
        card.AppendChild(Badge("不支持手柄", "Controller.Manual", false, ConsoleModeVisuals.Brush("#8E2323"), Brushes.White));
        return card;
    }

    private static FrameworkElementFactory Badge(string text, string binding, bool shownWhen, Brush surface, Brush ink)
    {
        var badge = new FrameworkElementFactory(typeof(Border));
        badge.SetValue(Border.BackgroundProperty, surface); badge.SetValue(Border.CornerRadiusProperty, new CornerRadius(4)); badge.SetValue(Border.PaddingProperty, new Thickness(9, 4, 9, 4));
        badge.SetValue(FrameworkElement.MarginProperty, new Thickness(8)); badge.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left); badge.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Bottom);
        badge.SetBinding(UIElement.VisibilityProperty, new Binding(binding) { Converter = new BadgeConverter(shownWhen) });
        var label = new FrameworkElementFactory(typeof(TextBlock)); label.SetValue(TextBlock.TextProperty, text); label.SetValue(TextBlock.FontSizeProperty, 14d); label.SetValue(TextBlock.ForegroundProperty, ink);
        badge.AppendChild(label); return badge;
    }
}
