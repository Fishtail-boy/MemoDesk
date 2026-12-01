using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MemoDesk.App.ViewModels;
using MemoDesk.App.Views;
using MemoDesk.Core.Domain;
using MemoDesk.Infrastructure.Settings;
using MemoDesk.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MemoDesk.Vault.UiProbe;

internal static partial class Program
{
    private static async Task CheckIslandAssetLayoutAndNavigation(IHost host, Window child, Action<int> showAssets)
    {
        var store = host.Services.GetRequiredService<SqliteDigitalAssetStore>();
        var url = new Uri("https://example.invalid/console/" + new string('a', 300));
        var asset = new DigitalAsset(Guid.NewGuid(), "窄窗资产", "服务器", url, "续费说明", new DateOnly(2028, 2, 29), null);
        store.Add(asset);
        try
        {
            var scale = VisualTreeHelper.GetDpi(child).DpiScaleX;
            showAssets((int)Math.Round(390 * scale));
            await Render();
            var viewport = (ScrollViewer)child.Content;
            var page = Descendants<DigitalAssetsView>(child).Single();
            var edit = Button(page, "编辑");
            var delete = Button(page, "删除");
            var linkButton = Descendants<Button>(page).Single(b => b.Tag is Uri uri && uri == url);
            Check("narrow-host-retains-full-asset-url", Equals(linkButton.ToolTip, url.AbsoluteUri));
            edit.Focus();
            Check("tab-from-edit-reaches-delete", edit.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next))
                && delete.IsKeyboardFocused);
            await Render();
            var position = delete.TransformToAncestor(viewport).TransformBounds(new Rect(delete.RenderSize));
            Check("narrow-host-brings-delete-button-into-view", position.Left >= -1 && position.Right <= viewport.ActualWidth + 1);
            var title = Descendants<TextBlock>(page).Single(t => t.Text == asset.Name);
            var titleBounds = title.TransformToAncestor(viewport).TransformBounds(new Rect(title.RenderSize));
            Check("asset-title-and-actions-fit-together-at-390", viewport.ScrollableWidth <= 1
                && titleBounds.Left >= -1 && titleBounds.Right <= viewport.ActualWidth + 1);
            Capture(child, "narrow-asset-actions.png");
            showAssets((int)Math.Round(700 * scale));
            await Render();
            Check("wide-asset-host-needs-no-horizontal-scrolling", viewport.ScrollableWidth <= 1);
            showAssets((int)Math.Round(280 * scale));
            await Render();
            var minWidth = ((ContentControl)viewport.Content).MinWidth;
            Check("long-url-does-not-widen-narrow-asset-host", viewport.ExtentWidth <= minWidth + 1 && viewport.ScrollableWidth > 0);
            viewport.ScrollToRightEnd();
            await Render();
            position = delete.TransformToAncestor(viewport).TransformBounds(new Rect(delete.RenderSize));
            Check("asset-actions-reachable-below-layout-minimum", position.Left >= -1 && position.Right <= viewport.ActualWidth + 1);
            showAssets((int)Math.Round(700 * scale));
            await Render();
            titleBounds = title.TransformToAncestor(viewport).TransformBounds(new Rect(title.RenderSize));
            position = delete.TransformToAncestor(viewport).TransformBounds(new Rect(delete.RenderSize));
            Check("widening-asset-host-clears-old-scroll-offset", viewport.HorizontalOffset <= 1 && viewport.ScrollableWidth <= 1
                && titleBounds.Left >= -1 && position.Right <= viewport.ActualWidth + 1);
            showAssets((int)Math.Round(320 * scale));
            var search = (TextBox)page.FindName("SearchBox");
            search.Text = "不存在的服务器";
            await Render();
            var reset = Button(page, "显示全部资产");
            var resetBounds = reset.TransformToAncestor(viewport).TransformBounds(new Rect(reset.RenderSize));
            Check("narrow-island-keeps-filter-reset-in-view", reset.IsVisible && resetBounds.Left >= -1
                && resetBounds.Right <= viewport.ActualWidth + 1 && viewport.ScrollableWidth <= 1);
            Click(reset);
            await Render();
            Check("island-filter-reset-brings-back-asset-card", !reset.IsVisible
                && Descendants<TextBlock>(page).Any(t => t.IsVisible && t.Text == asset.Name));
            showAssets((int)Math.Round(700 * scale));
            await CheckFallbackSettingsNavigation(host);
        }
        finally { store.Delete(asset.Id); }
    }

    private static async Task CheckFallbackSettingsNavigation(IHost host)
    {
        var widget = host.Services.GetRequiredService<MemoWidgetWindow>();
        var settings = host.Services.GetRequiredService<SettingsViewModel>();
        var stored = host.Services.GetRequiredService<AppSettings>();
        var originalHotkey = stored.Hotkey;
        var savedKey = stored.ApiKey;
        try
        {
            widget.ShowPreferences();
            await Render();
            Click(Button(widget, "数字资产"));
            widget.ShowPreferences();
            var panel = (ContentControl)widget.FindName("PreferencesPanel");
            var preferences = (IslandPreferencesView)panel.Content;
            const string draft = "synthetic-pending-input";
            ((PasswordBox)preferences.FindName("ApiKeyBox")).Password = draft;
            widget.ShowPreferences();
            await Render();
            Check("reopening-active-fallback-settings-preserves-draft", ReferenceEquals(panel.Content, preferences) && settings.ApiKeyInput == draft);
            Click(Button(preferences, "重新绑定"));
            Check("fallback-hotkey-recording-starts", settings.HotkeyIsRecording);
            var hotkey = (TextBox)preferences.FindName("HotkeyBox");
            RaiseEscape(hotkey);
            Check("escape-cancels-recording-without-closing-settings", panel.IsVisible && !settings.HotkeyIsRecording && stored.Hotkey == originalHotkey);
            var keepOpen = (MenuItem)widget.FindName("KeepOpenMenuItem");
            keepOpen.IsChecked = true;
            keepOpen.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check("keep-open-does-not-navigate-away-from-settings", stored.Widget.KeepOpen && panel.IsVisible && ReferenceEquals(panel.Content, preferences)
                && settings.ApiKeyInput == draft);
            Click(Button(widget, "⌃"));
            Click((Button)widget.FindName("CompactButton"));
            await Render();
            Check("expanding-restores-settings-draft-and-keyboard-focus", panel.IsVisible && ReferenceEquals(panel.Content, preferences)
                && settings.ApiKeyInput == draft && panel.IsKeyboardFocusWithin);
            Click(Button(widget, "⌃"));
            widget.ShowPreferences();
            Check("tray-reopens-collapsed-settings-with-draft", panel.IsVisible && ReferenceEquals(panel.Content, preferences)
                && settings.ApiKeyInput == draft && ((PasswordBox)preferences.FindName("ApiKeyBox")).Password == draft);
            Check("expanding-does-not-save-settings-draft", stored.ApiKey == savedKey);
            widget.ShowVaultModule();
            var vaultTab = (FrameworkElement)widget.FindName("VaultPanel");
            Check("vault-shortcut-overrides-active-settings", vaultTab.IsVisible && !panel.IsVisible);
            widget.ShowPreferences();
            var assetTab = Button(widget, "数字资产");
            assetTab.Focus();
            assetTab.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(assetTab),
                Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            var assets = (FrameworkElement)widget.FindName("AssetsPanel");
            Check("fallback-returns-from-settings-to-assets", assets.IsVisible && !panel.IsVisible);
            RaiseEscape(assetTab);
            Check("unhandled-escape-still-collapses-island", ((FrameworkElement)widget.FindName("CompactBar")).IsVisible);
        }
        finally { widget.Close(); }
    }

    private static void RaiseEscape(UIElement target)
    {
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target),
            Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(key);
        if (key.Handled) return;
        key.RoutedEvent = Keyboard.KeyDownEvent;
        target.RaiseEvent(key);
    }
}
