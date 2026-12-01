using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using MemoDesk.App.Controls;
using MemoDesk.App.ViewModels;
using MemoDesk.App.Views;
using MemoDesk.Core.Domain;
using MemoDesk.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MemoDesk.Vault.UiProbe;

internal static partial class Program
{
    private static async Task AssetFilterWorkflowChecks(Window main, IHost host)
    {
        var store = host.Services.GetRequiredService<SqliteDigitalAssetStore>();
        var page = Descendants<DigitalAssetsView>(main).Single();
        var search = (TextBox)page.FindName("SearchBox");
        var filter = Descendants<ComboBox>(page).Single();
        var model = (DigitalAssetsViewModel)page.DataContext;
        const string name = "剪辑会员";
        var original = new DigitalAsset(Guid.NewGuid(), name, "账号会员", null, "测试续费", new DateOnly(2020, 3, 1), null);
        store.Add(original);
        model.Refresh();
        search.Text = name;
        filter.SelectedItem = model.StatusFilters.Single(f => f.Status == AssetExpirationStatus.Expired);
        await Render();
        Check("search-and-expired-filter-find-membership", model.Rows.Single().Asset.Id == original.Id);

        async Task OpenEditor(string action, Action<DigitalAssetEditWindow> interact)
        {
            var interaction = main.Dispatcher.InvokeAsync(() =>
            {
                var editor = Application.Current.Windows.OfType<DigitalAssetEditWindow>().Single();
                try { interact(editor); }
                finally { if (editor.IsVisible) editor.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            Click(Button(page, action));
            await interaction;
            await Render();
        }

        await OpenEditor("编辑", editor =>
        {
            var date = (DateField)editor.FindName("ExpirationDateField");
            var text = (TextBox)date.FindName("TextPart");
            var nameBox = (TextBox)editor.FindName("NameBox");
            nameBox.Text = "未保存的会员名称";
            text.Focus();
            Click((Button)date.FindName("DropButton"));
            var popup = (Popup)date.FindName("DatePopup");
            Check("date-calendar-is-open-before-escape", popup.IsOpen);
            KeyFromFocusedInput(Key.Left);
            var calendar = (Calendar)date.FindName("Calendar");
            Check("date-arrows-can-preview-a-day-in-previous-month", popup.IsOpen && calendar.SelectedDate == new DateTime(2020, 2, 29)
                && text.Text == "2020-03-01");
            KeyFromFocusedInput(Key.Escape);
            Check("escape-closes-only-calendar-and-returns-focus", editor.IsVisible && !popup.IsOpen && text.IsKeyboardFocused
                && text.Text == "2020-03-01");
            Click((Button)date.FindName("DropButton"));
            KeyFromFocusedInput(Key.Right);
            KeyFromFocusedInput(Key.Right);
            KeyFromFocusedInput(Key.Enter);
            Check("enter-confirms-calendar-preview-without-saving-editor", editor.IsVisible && !popup.IsOpen
                && text.Text == "2020-03-03" && text.IsKeyboardFocused);

            text.Text = "2020-02-31";
            date.CommitText();
            KeyFromFocusedInput(Key.Escape);
            Check("escape-restores-last-date-and-keeps-other-edits", editor.IsVisible && date.IsValid
                && text.Text == "2020-03-03" && nameBox.Text == "未保存的会员名称");
            KeyFromFocusedInput(Key.Escape);
            Check("escape-on-restored-date-cancels-asset-editor", !editor.IsVisible && editor.DialogResult == false);
        });
        Check("cancelling-from-date-input-preserves-stored-asset", store.List().Single(a => a.Id == original.Id) == original);
        await Dialog<DigitalAssetEditWindow>(Application.Current, () => Click(Button(page, "编辑")), async editor =>
        {
            var date = (DateField)editor.FindName("ExpirationDateField");
            var open = (Button)date.FindName("DropButton");
            var popup = (Popup)date.FindName("DatePopup");
            var calendar = (Calendar)date.FindName("Calendar");
            var day = new DateTime(2020, 3, 5);
            Click(open);
            await Render();
            CalendarDayButton DayButton() => Descendants<CalendarDayButton>(calendar).Single(b => Equals(b.DataContext, day));
            var calendarPeer = UIElementAutomationPeer.CreatePeerForElement(calendar);
            var grid = (IGridProvider)calendarPeer.GetPattern(PatternInterface.Grid);
            var target = DayButton();
            var cell = grid.GetItem(Grid.GetRow(target) - 1, Grid.GetColumn(target));
            ((IInvokeProvider)cell.GetPatternProvider(InvokePatternIdentifiers.Pattern.Id)).Invoke();
            await Render();
            Check("invoking-a-calendar-day-applies-it-to-editor", !popup.IsOpen && date.SelectedDate == day && editor.IsVisible);
            Click(open);
            await Render();
            DayButton().RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseUpEvent });
            await Render();
            Check("clicking-selected-day-again-closes-calendar", !popup.IsOpen && date.SelectedDate == day && editor.IsVisible);
            editor.Close();
        });

        await OpenEditor("编辑", editor =>
        {
            var date = (DateField)editor.FindName("ExpirationDateField");
            ((TextBox)date.FindName("TextPart")).Text = "2099-12-31";
            Click(Button(editor, "保存资产"));
        });
        bool HasSaveNotice(string assetName) => Descendants<TextBlock>(page)
            .Any(t => t.IsVisible && t.Text.Contains(assetName) && t.Text.Contains("已保存"));
        Check("renewing-preserves-search-and-expired-filter", search.Text == name && model.Rows.Count == 0
            && model.SelectedFilter?.Status == AssetExpirationStatus.Expired && store.List().Single(a => a.Id == original.Id).ExpirationDate == new DateOnly(2099, 12, 31));
        Check("renewing-explains-why-saved-membership-left-the-list", HasSaveNotice(name));
        Capture(main, "renewed-membership-filter.png");

        search.Text = "未匹配的关键词";
        await Render();
        Check("new-search-clears-old-save-notice", !HasSaveNotice(name));
        const string addedName = "备用服务器";
        await OpenEditor("＋ 添加资产", editor =>
        {
            ((TextBox)editor.FindName("NameBox")).Text = addedName;
            Click(Button(editor, "保存资产"));
        });
        Check("filtered-add-confirms-hidden-asset", HasSaveNotice(addedName) && model.Rows.Count == 0);
        await OpenEditor("＋ 添加资产", editor => editor.Close());
        Check("cancel-does-not-report-a-new-save", !HasSaveNotice(addedName));
        var reset = Button(page, "显示全部资产");
        Check("empty-filtered-list-offers-one-click-reset", reset.IsVisible);
        Click(reset);
        await Render();
        Check("show-all-restores-records-and-search-focus", search.Text.Length == 0 && model.SelectedFilter?.Status == null
            && search.IsKeyboardFocused && !reset.IsVisible && model.Rows.Any(r => r.Asset.Id == original.Id)
            && model.Rows.Any(r => r.Asset.Name == addedName));
    }

    private static void KeyFromFocusedInput(Key key)
    {
        var source = PresentationSource.FromVisual((UIElement)Keyboard.FocusedElement);
        InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    private static async Task AssetEditConflictChecks(Window main, IHost host)
    {
        var store = host.Services.GetRequiredService<SqliteDigitalAssetStore>();
        var model = host.Services.GetRequiredService<DigitalAssetsViewModel>();
        var original = new DigitalAsset(Guid.NewGuid(), "Synthetic concurrent renewal", "服务器",
            new Uri("https://example.invalid/console#old"), "original", new DateOnly(2028, 2, 29), null);
        store.Add(original);
        model.Refresh();
        await Render();

        var renewed = original with { Link = new Uri("https://example.invalid/console#renewed") };
        async Task Edit(Action<DigitalAssetEditWindow> interact)
        {
            var edit = Descendants<Button>(main).Single(b => Equals(b.Content, "编辑") && b.Tag is DigitalAsset a && a.Id == original.Id);
            var interaction = main.Dispatcher.InvokeAsync(() =>
            {
                var editor = Application.Current.Windows.OfType<DigitalAssetEditWindow>().Single();
                try { interact(editor); }
                finally { if (editor.IsVisible) editor.Close(); }
            }, DispatcherPriority.ApplicationIdle);
            Click(edit);
            await interaction;
        }

        await Edit(editor =>
        {
            var date = (DateField)editor.FindName("ExpirationDateField");
            var text = (TextBox)date.FindName("TextPart");
            text.Text = "18:30";
            date.CommitText();
            Check("asset-date-rejects-time-only-input", !date.IsValid && text.Text == "18:30");
            text.Text = "2027-02-29";
            date.CommitText();
            Check("asset-rejects-non-leap-february-29", !date.IsValid);
            text.Text = "2028/02/29";
            date.CommitText();
            Check("asset-accepts-leap-day-after-invalid-input", date.IsValid && text.Text == "2028-02-29"
                && date.SelectedDate == new DateTime(2028, 2, 29));

            // A second connection changes just the URL fragment after this editor has opened.
            Check("other-writer-renews-asset", store.Update(renewed));
            var description = (TextBox)editor.FindName("DescriptionBox");
            description.Text = "unsaved draft";
            Click(Button(editor, "保存资产"));
            Check("old-editor-reports-conflict-and-retains-draft", editor.IsVisible && description.Text == "unsaved draft"
                && ((TextBlock)editor.FindName("ErrorText")).Text.Contains("修改"));
        });
        var afterEdit = store.List().Single(a => a.Id == original.Id);
        Check("old-editor-preserves-renewed-link", afterEdit.Link?.Fragment == "#renewed" && afterEdit.Description == original.Description);
        model.Delete(original);
        Check("old-delete-cannot-remove-renewed-asset", store.List().Any(a => a.Id == original.Id) && model.ErrorText is not null);
        await Render();
        await Edit(editor =>
        {
            Check("reopened-editor-shows-renewed-link", ((TextBox)editor.FindName("LinkBox")).Text.EndsWith("#renewed", StringComparison.Ordinal));
            var text = (TextBox)((DateField)editor.FindName("ExpirationDateField")).FindName("TextPart");
            text.Text = "18:30";
            Click(Button(editor, "保存资产"));
            Check("invalid-date-save-leaves-editor-open-and-stored-date-intact", editor.IsVisible
                && ((TextBlock)editor.FindName("ErrorText")).Text.Contains("日期")
                && store.List().Single(a => a.Id == original.Id).ExpirationDate == afterEdit.ExpirationDate);
            Check("invalid-date-save-focuses-date-input", text.IsKeyboardFocused);

            var time = (TextBox)((TimeField)editor.FindName("ExpirationTimeField")).FindName("TextPart");
            text.Text = "2029-6-1";
            time.Text = "26:45";
            Click(Button(editor, "保存资产"));
            Check("invalid-time-save-focuses-time-input", time.IsKeyboardFocused && time.Text == "26:45");
            time.Text = "16:30";
            text.Text = "";
            Click(Button(editor, "保存资产"));
            Check("missing-date-with-time-focuses-date-and-keeps-time", text.IsKeyboardFocused && time.Text == "16:30");

            text.Text = "2029-6-1";
            Check("confirmed-current-asset-can-be-deleted", store.Delete(afterEdit));
            Click(Button(editor, "保存资产"));
            Check("save-after-delete-keeps-draft-and-does-not-recreate-asset", editor.IsVisible
                && ((TextBlock)editor.FindName("ErrorText")).Text.Contains("删除")
                && text.Text.Contains("2029") && store.List().All(a => a.Id != original.Id));
        });
        Check("closing-stale-editor-refreshes-manager-list", model.Rows.All(r => r.Asset.Id != original.Id));
    }
}
