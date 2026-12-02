using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace UpJira.Widget;

// Libreta de trabajo: una nota por línea, agrupadas por fecha (como la libreta en papel). Se guardan en UpJira
// y /horas-jira las usa como pista de en qué se trabajó cada día. Vista por semana (lun–dom) o por mes.
// Híbrida: pegada al escritorio (detrás de las ventanas) o flotante; Ctrl+Alt+N la trae al frente para escribir.
public partial class MainWindow : Window
{
    private const int DailyMinutes = 8 * 60;
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-AR");

    private readonly NotesClient _client = new();
    private readonly WidgetSettings _settings = WidgetSettings.Load();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private DateOnly _anchor = Today;
    private bool _editing;
    private Style? _flatButton;
    private readonly DesktopHost _desktop;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    public MainWindow()
    {
        InitializeComponent();
        _flatButton = (Style)PinButton.Style;
        _desktop = new DesktopHost(this);
        _desktop.HotkeyPressed += BringToFront;
        SourceInitialized += (_, _) =>
        {
            _desktop.Attach();
            ApplyMode();
        };
        // En modo escritorio, al hacer clic en otra ventana la libreta vuelve al fondo.
        Deactivated += (_, _) => { if (_settings.DesktopMode && !_editing) _desktop.SendToBack(); };
        ApplySettings();
        DayPicker.SelectedDate = DateTime.Today;
        NoteInput.TextChanged += (_, _) => Placeholder.Visibility = NoteInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _timer.Tick += async (_, _) => { if (!_editing) await LoadAsync(); };
        _timer.Start();
        Activated += async (_, _) => { if (!_editing) await LoadAsync(); };
        Loaded += async (_, _) => { NoteInput.Focus(); await LoadAsync(); };
        // Se guarda al mover/redimensionar (no solo al cerrar): al apagar la PC la ventana no siempre llega a Closing.
        LocationChanged += (_, _) => SaveBounds();
        SizeChanged += (_, _) => SaveBounds();
    }

    private void ApplySettings()
    {
        Width = _settings.Width;
        Height = _settings.Height;
        if (_settings.Left is { } left && _settings.Top is { } top
            && left >= SystemParameters.VirtualScreenLeft && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 50
            && top >= SystemParameters.VirtualScreenTop && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 50)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        else
        {
            // Primera vez: esquina inferior derecha del escritorio, arriba de la barra de tareas.
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = SystemParameters.WorkArea.Right - Width - 16;
            Top = SystemParameters.WorkArea.Bottom - Height - 16;
        }
        UpdateChrome();
    }

    // Escritorio: sin barra de tareas, sin "siempre visible", al fondo. Flotante: ventana normal con 📌 opcional.
    private void ApplyMode()
    {
        var desktop = _settings.DesktopMode;
        Topmost = !desktop && _settings.Topmost;
        ShowInTaskbar = !desktop;
        _desktop.SetDesktopMode(desktop);
        UpdateChrome();
    }

    private void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        NoteInput.Focus();
    }

    private void UpdateChrome()
    {
        var desktop = _settings.DesktopMode;
        DockButton.Content = desktop ? "⇱" : "⇲";
        DockButton.ToolTip = desktop
            ? "Sacar como ventana flotante"
            : "Fijar al escritorio (detrás de las ventanas; Ctrl+Alt+N la trae al frente)";
        PinButton.Visibility = desktop ? Visibility.Collapsed : Visibility.Visible;
        MinimizeButton.Visibility = desktop ? Visibility.Collapsed : Visibility.Visible;
        PinButton.Content = Topmost ? "📌" : "📍";
        PinButton.Opacity = Topmost ? 1 : 0.5;
        ModeButton.Content = _settings.MonthView ? "Mes" : "Semana";
    }

    private (DateOnly From, DateOnly To) Range()
    {
        if (_settings.MonthView)
        {
            var first = new DateOnly(_anchor.Year, _anchor.Month, 1);
            return (first, first.AddMonths(1).AddDays(-1));
        }
        var monday = _anchor.AddDays(-(((int)_anchor.DayOfWeek + 6) % 7));
        return (monday, monday.AddDays(6));
    }

    private async Task LoadAsync()
    {
        var (from, to) = Range();
        RangeLabel.Text = _settings.MonthView
            ? Capitalize(from.ToString("MMMM yyyy", Spanish))
            : $"{from:dd/MM} – {to:dd/MM/yyyy}";
        List<NoteDayDto> days;
        try
        {
            days = await _client.GetAsync(from, to);
        }
        catch (Exception ex)
        {
            StatusText.Text = $"UpJira no responde en localhost:5100 ({ex.GetType().Name}). Correr start-upjira.ps1";
            return;
        }
        Render(days, from, to);
        StatusText.Text = $"{days.Sum(d => d.Notes.Count)} notas · actualizado {DateTime.Now:HH:mm}"
            + (_desktop.HotkeyRegistered ? " · Ctrl+Alt+N" : " · Ctrl+Alt+N ocupado por otra app");
    }

    private void Render(List<NoteDayDto> days, DateOnly from, DateOnly to)
    {
        DaysPanel.Children.Clear();
        // Hoy siempre aparece (aunque esté vacío) si cae en el rango, así se ve dónde va lo que se escribe.
        if (Today >= from && Today <= to && days.All(d => d.Day != Today))
            days.Insert(0, new NoteDayDto(Today, null, []));

        if (days.Count == 0)
        {
            DaysPanel.Children.Add(new TextBlock { Text = "Sin notas en este período.", Foreground = Palette.Muted, Margin = new Thickness(0, 12, 0, 0) });
            return;
        }
        foreach (var day in days.OrderByDescending(d => d.Day))
        {
            DaysPanel.Children.Add(DayHeader(day));
            foreach (var note in day.Notes) DaysPanel.Children.Add(NoteRow(day.Day, note));
        }
    }

    private UIElement DayHeader(NoteDayDto day)
    {
        var grid = new Grid { Margin = new Thickness(0, 10, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(Rule(0));
        var label = new TextBlock
        {
            Text = $"{day.Day:dd/MM/yyyy} · {day.Day.ToString("ddd", Spanish).TrimEnd('.')}",
            FontWeight = day.Day == Today ? FontWeights.Bold : FontWeights.SemiBold,
            Foreground = day.Day == Today ? Palette.Accent : Palette.Ink,
            Margin = new Thickness(6, 0, 6, 0),
        };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);
        grid.Children.Add(Rule(2));

        if (day.JiraMinutes is { } minutes)
        {
            var full = minutes >= DailyMinutes;
            var jira = new TextBlock
            {
                Text = $"Jira {FormatMinutes(minutes)}{(full ? " ✓" : "")}",
                Foreground = full ? Palette.Ok : Palette.Warn,
                FontSize = 11,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Horas cargadas en Jira ese día (según la última consulta o carga desde UpJira)",
            };
            Grid.SetColumn(jira, 3);
            grid.Children.Add(jira);
        }
        return grid;
    }

    private static Border Rule(int column)
    {
        var rule = new Border { Height = 1, Background = Palette.Rule, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(rule, column);
        return rule;
    }

    private UIElement NoteRow(DateOnly day, NoteDto note)
    {
        var grid = new Grid { Margin = new Thickness(4, 1, 0, 1), Background = Brushes.Transparent };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new TextBlock
        {
            Text = $"- {note.Text}",
            TextWrapping = TextWrapping.Wrap,
            ToolTip = note.Kind == "nota"
                ? "Nota cargada con /horas-jira -m (suma tiempo). Doble clic para editar."
                : "Doble clic para editar",
        };
        if (note.Kind == "nota") text.Foreground = Palette.Muted;

        var delete = new Button { Content = "✕", Style = _flatButton, FontSize = 10, Visibility = Visibility.Hidden, ToolTip = "Borrar" };
        Grid.SetColumn(delete, 1);
        grid.MouseEnter += (_, _) => delete.Visibility = Visibility.Visible;
        grid.MouseLeave += (_, _) => delete.Visibility = Visibility.Hidden;

        delete.Click += async (_, _) =>
        {
            if (MessageBox.Show(this, $"¿Borrar la nota del {day:dd/MM}?\n\n{note.Text}", "Libreta", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            await RunAsync(() => _client.DeleteAsync(day, note.Text));
        };

        text.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) StartEdit(grid, text, day, note);
        };

        grid.Children.Add(text);
        grid.Children.Add(delete);
        return grid;
    }

    private void StartEdit(Grid grid, TextBlock text, DateOnly day, NoteDto note)
    {
        _editing = true;
        var editor = new TextBox { Text = note.Text, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(2) };
        text.Visibility = Visibility.Collapsed;
        grid.Children.Add(editor);
        editor.Focus();
        editor.SelectAll();

        async Task Finish(bool save)
        {
            if (!_editing) return;
            _editing = false;
            var value = editor.Text.Trim();
            if (save && value.Length > 0 && value != note.Text) await RunAsync(() => _client.UpdateAsync(day, note.Text, value));
            else await LoadAsync();
        }

        editor.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await Finish(true); }
            else if (e.Key == Key.Escape) { e.Handled = true; await Finish(false); }
        };
        editor.LostKeyboardFocus += async (_, _) => await Finish(true);
    }

    private async void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _settings.DesktopMode)
        {
            e.Handled = true;
            _desktop.SendToBack();
            return;
        }
        if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        e.Handled = true;
        var text = NoteInput.Text.Trim();
        if (text.Length == 0) return;
        var day = DateOnly.FromDateTime(DayPicker.SelectedDate ?? DateTime.Today);
        await RunAsync(async () =>
        {
            await _client.AddAsync(day, text);
            NoteInput.Clear();
            _anchor = day; // que se vea el día donde quedó la nota
        });
    }

    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"No se pudo guardar: {ex.Message}";
            return;
        }
        await LoadAsync();
    }

    private async void OnPrevious(object sender, RoutedEventArgs e) => await Move(-1);
    private async void OnNext(object sender, RoutedEventArgs e) => await Move(1);

    private async Task Move(int direction)
    {
        _anchor = _settings.MonthView ? _anchor.AddMonths(direction) : _anchor.AddDays(7 * direction);
        await LoadAsync();
    }

    private async void OnToday(object sender, RoutedEventArgs e)
    {
        _anchor = Today;
        DayPicker.SelectedDate = DateTime.Today;
        await LoadAsync();
    }

    private async void OnToggleMode(object sender, RoutedEventArgs e)
    {
        _settings.MonthView = !_settings.MonthView;
        _settings.Save();
        UpdateChrome();
        await LoadAsync();
    }

    private void OnToggleDock(object sender, RoutedEventArgs e)
    {
        _settings.DesktopMode = !_settings.DesktopMode;
        _settings.Save();
        ApplyMode();
        if (!_settings.DesktopMode) BringToFront();
    }

    private void OnTogglePin(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        _settings.Topmost = Topmost;
        _settings.Save();
        UpdateChrome();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await LoadAsync();
    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnDragWindow(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void SaveBounds()
    {
        if (!IsLoaded || WindowState != WindowState.Normal) return;
        _settings.Left = Left;
        _settings.Top = Top;
        _settings.Width = Width;
        _settings.Height = Height;
        _settings.Save();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        SaveBounds();
        _settings.Save();
        _desktop.Dispose();
        _client.Dispose();
        base.OnClosing(e);
    }


    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], Spanish) + text[1..];

    private static string FormatMinutes(int minutes) => (minutes / 60, minutes % 60) switch
    {
        (0, var m) => $"{m}m",
        (var h, 0) => $"{h}h",
        (var h, var m) => $"{h}h {m}m",
    };
}
