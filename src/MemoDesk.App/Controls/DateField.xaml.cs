using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MemoDesk.App.Controls;

/// <summary>
/// 统一日期字段：固定 yyyy-MM-dd 显示，支持键入、日历弹层、今天/明天/清除。
/// 非法输入保留文本并提示，不会静默变成今天。
/// </summary>
public partial class DateField : UserControl
{
    public static readonly DependencyProperty SelectedDateProperty = DependencyProperty.Register(
        nameof(SelectedDate),
        typeof(DateTime?),
        typeof(DateField),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedDateChanged));

    private static readonly string[] Formats = { "yyyy-M-d", "yyyy/M/d" };
    private bool _updatingText;
    private string FormattedDate => SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

    public DateField()
    {
        InitializeComponent();
        UpdateText();
    }

    public bool IsValid { get; private set; } = true;

    public string? ValidationError { get; private set; }

    public TimeZoneInfo TimeZone { get; set; } = TimeZoneInfo.Local;

    private DateTime Today => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZone).Date;

    public DateTime? SelectedDate
    {
        get => (DateTime?)GetValue(SelectedDateProperty);
        set => SetValue(SelectedDateProperty, value);
    }

    /// <summary>提交当前文本并更新验证状态；供保存/查询前调用。</summary>
    public void CommitText() => TryCommitText();

    private static void OnSelectedDateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is DateField field)
        {
            field.UpdateText();
        }
    }

    private void UpdateText()
    {
        _updatingText = true;
        try
        {
            TextPart.Text = FormattedDate;
            ClearError();
        }
        finally
        {
            _updatingText = false;
        }
    }

    private void TextPart_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            TryCommitText();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && (DatePopup.IsOpen || !IsValid || TextPart.Text != FormattedDate))
        {
            UpdateText();
            DatePopup.IsOpen = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Down && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            OpenPopup();
            e.Handled = true;
        }
    }

    private void TextPart_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!DatePopup.IsOpen)
        {
            TryCommitText();
        }
    }

    private void DropButton_Click(object sender, RoutedEventArgs e) => OpenPopup();

    private void OpenPopup()
    {
        if (!IsEnabled)
        {
            return;
        }

        Calendar.DisplayMode = CalendarMode.Month;
        Calendar.SelectedDate = SelectedDate;
        Calendar.DisplayDate = SelectedDate ?? Today;
        DatePopup.IsOpen = true;
        Calendar.Focus();
    }

    private void CalendarButton_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is CalendarDayButton { DataContext: DateTime day })
            AcceptDate(day);
    }

    private void Popup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DatePopup.IsOpen = false;
            TextPart.Focus();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Space && e.OriginalSource is CalendarDayButton { DataContext: DateTime day })
        {
            AcceptDate(day);
            e.Handled = true;
        }
    }

    private void Calendar_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        while (source is not null && source is not CalendarDayButton)
        {
            source = VisualTreeHelper.GetParent(source);
        }

        if (source is not CalendarDayButton { IsEnabled: true, DataContext: DateTime day })
        {
            return;
        }

        // 等日历处理完鼠标捕获后再收起，包括再次点击已选日期的情况。
        Dispatcher.BeginInvoke(
            () =>
            {
                if (DatePopup.IsOpen) AcceptDate(day);
            },
            DispatcherPriority.Input);
    }

    private void Today_Click(object sender, RoutedEventArgs e) => AcceptDate(Today);

    private void Tomorrow_Click(object sender, RoutedEventArgs e) => AcceptDate(Today.AddDays(1));

    private void Clear_Click(object sender, RoutedEventArgs e) => AcceptDate(null);

    private void AcceptDate(DateTime? date)
    {
        SetCurrentValue(SelectedDateProperty, date);
        UpdateText();
        DatePopup.IsOpen = false;
        TextPart.Focus();
    }

    private void TryCommitText()
    {
        if (_updatingText)
        {
            return;
        }

        var text = TextPart.Text.Trim();
        if (text.Length == 0)
        {
            SetCurrentValue(SelectedDateProperty, null);
            ClearError();
            return;
        }

        if (DateTime.TryParseExact(text, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            SetCurrentValue(SelectedDateProperty, date);
            UpdateText();
            return;
        }

        ShowError("日期格式无效，请使用 yyyy-MM-dd。");
    }

    private void ShowError(string message)
    {
        IsValid = false;
        ValidationError = message;
        TextPart.ToolTip = message;
        TextPart.SetResourceReference(TextBox.ForegroundProperty, "DangerBrush");
    }

    private void ClearError()
    {
        IsValid = true;
        ValidationError = null;
        TextPart.ToolTip = null;
        TextPart.SetResourceReference(TextBox.ForegroundProperty, "InkBrush");
    }
}
