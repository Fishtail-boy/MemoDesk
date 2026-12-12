using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using MemoDesk.App.Services;
using MemoDesk.App.ViewModels;
using MemoDesk.App.Views;
using MemoDesk.Core;
using MemoDesk.Infrastructure.Queries;
using MemoDesk.Infrastructure.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MemoDesk.Vault.UiProbe;

internal static partial class Program
{
    // Run the workbench's production event handlers on a dispatcher without starting
    // the tray, workers, notifications or the normal Windows profile.
    private sealed class WorkbenchProbeApplication : App.App
    {
        protected override void OnStartup(StartupEventArgs e) { }
        protected override void OnExit(ExitEventArgs e) { }
    }

    private static async Task WorkbenchChecks(WorkbenchProbeApplication shell, Window main, IHost host)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var type = typeof(App.App);
        type.GetField("_host", flags)!.SetValue(shell, host);
        type.GetField("_vaultLocks", flags)!.SetValue(shell, host.Services.GetRequiredService<VaultLockCoordinator>());
        var settings = host.Services.GetRequiredService<AppSettings>();
        settings.Widget = settings.Widget with { Visible = false };
        foreach (var method in new[] { "ConfigureMainWindow", "ConfigureQuickCapture", "ConfigureWidget" })
            type.GetMethod(method, flags)!.Invoke(shell, null);
        var status = host.Services.GetRequiredService<HotkeyStatus>();
        status.SetConfigured(settings.Hotkey, true, null);
        var memos = host.Services.GetRequiredService<MemosViewModel>();
        await Render();
        var page = Descendants<MemosView>(main).Single();
        bool Shows(string text) => Descendants<TextBlock>(page).Any(t => t.IsVisible && t.Text == text);
        Check("blank-workbench-shows-active-capture-shortcut", memos.Rows.Count == 0 && Shows(AppDefaults.QuickCaptureHotkey)
            && Shows(memos.EmptyHint) && memos.EmptyHint.Contains("记一条"));
        Capture(main, "first-use-workbench.png");
        var capture = host.Services.GetRequiredService<QuickCaptureWindow>();
        var input = (TextBox)capture.FindName("InputBox");
        InvokeButton(Button(page, "记一条"));
        await Wait(() => capture.IsVisible && input.IsKeyboardFocused);
        const string note = "首次录入 验收原文";
        input.Text = note;
        KeyFromFocusedInput(Key.Enter);
        await Wait(() => !capture.IsVisible && memos.Rows.Any(r => r.Content == note));
        var query = host.Services.GetRequiredService<ItemQueryService>();
        Check("capture-from-workbench-persists-original", query.GetUnifiedMemos(MemoFilter.Unprocessed).Single().Content == note);

        var search = Descendants<TextBox>(page).Single();
        search.Text = "找不到的关键词";
        var submit = Button(page, "搜索");
        Check("mouse-search-action-visible-after-typing", submit.IsVisible && submit.IsEnabled);
        InvokeButton(submit);
        await Wait(() => memos.Rows.Count == 0 && Shows("没有匹配的备忘。"));
        search.Text = "验收原文";
        search.Focus();
        KeyFromFocusedInput(Key.Enter);
        await Wait(() => memos.Rows.Count == 1 && Shows(note));
        Check("enter-search-finds-captured-memo", Shows(note));
        InvokeButton(Button(main, "设置"));
        IslandPreferencesView? FindSettings() => shell.Windows.OfType<Window>().SelectMany(Descendants<IslandPreferencesView>)
            .FirstOrDefault(p => p.IsVisible);
        await Wait(() => FindSettings() is not null);
        var prefs = FindSettings()!;
        var native = File.Exists(Path.Combine(AppContext.BaseDirectory, "Island", "daozai.exe"));
        Check(native ? "native-island-hosts-settings" : "fallback-island-hosts-settings",
            native ? Window.GetWindow(prefs) is not MemoWidgetWindow : Window.GetWindow(prefs) is MemoWidgetWindow);
        Check("workbench-opens-existing-settings-and-keeps-search", search.Text == "验收原文" && page.IsVisible
            && Button(prefs, "测试系统通知").IsVisible);
        Capture(Window.GetWindow(prefs)!, "workbench-opened-settings.png");
        InvokeButton(Button(prefs, "重新绑定"));
        var preferences = host.Services.GetRequiredService<SettingsViewModel>();
        await Wait(() => preferences.HotkeyIsRecording);
        const string replacement = "Ctrl+Alt+Shift+F9";
        preferences.CommitHotkeyRecording(replacement);
        await Render();
        Check("updated-shortcut-reflected-on-workbench", settings.Hotkey == replacement && Shows(replacement));
        status.SetConfigured(replacement, false, "测试注册失败");
        await Render();
        Check("unavailable-shortcut-keeps-capture-available", Shows("快捷键不可用") && Button(page, "记一条").IsEnabled);
    }

    private static void InvokeButton(Button button)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
    }
}
