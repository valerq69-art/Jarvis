using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Jarvis.App.Services;
using Jarvis.Core.Settings;
using Jarvis.Voice.Recognition;

namespace Jarvis.App.Views.Pages;

/// <summary>Главная страница: переписка, картинки и большая кнопка микрофона.</summary>
public sealed class HomePage : UserControl, IPage
{
    private readonly JarvisController _c;
    private readonly TextBlock _state = K.Text("", 20);
    private readonly TextBlock _voice = K.Hint("");
    private readonly TextBlock _setup = K.Hint("");
    private readonly StackPanel _chat = new();
    private readonly ScrollViewer _scroll;
    private readonly WrapPanel _chips = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly ObservableCollection<string> _log = new();
    private readonly System.Windows.Shapes.Ellipse _ring;
    private readonly TextBox _input;
    private readonly Button _pause, _disable;
    private byte[]? _picture;

    public HomePage(JarvisController c)
    {
        _c = c;
        _state.FontWeight = FontWeights.SemiBold;
        _pause = K.Btn("Пауза", () => { _c.TogglePause(); Refresh(); }, tip: "Приостановить/продолжить выполнение шаблона");
        _disable = K.Btn("Отключить голос", () => { _c.SetDisabled(!_c.IsDisabled); Refresh(); }, tip: "Аналог «Джарвис, отключись»");
        var buttons = K.Row(
            K.Btn("■ Стоп", () => _c.StopEverything("Остановлено"), "DangerButton", "Немедленно остановить всё и отпустить клавиши"),
            _pause, _disable,
            K.Btn("Перезапустить голос", () => System.Threading.Tasks.Task.Run(_c.StartVoice)),
            K.Btn("Очистить чат", () => _c.ClearChat()),
            K.Btn("Скрыть в трей", () => Window.GetWindow(this)?.Hide()));

        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _chat, Padding = new Thickness(0, 0, 8, 0) };

        // Поля с текстом внутри пузырей перехватывают колёсико, поэтому прокручиваем чат сами.
        _scroll.PreviewMouseWheel += (_, e) =>
        {
            _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - e.Delta / 2.0);
            e.Handled = true;
        };

        _input = new TextBox { FontSize = 15, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _input.KeyDown += (_, e) => { if (e.Key == Key.Enter) Send(); };
        // Ctrl+V с картинкой прикрепляет её; обычный текст вставляется как всегда.
        _input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) != 0 && PasteImage()) e.Handled = true;
        };

        _ring = new System.Windows.Shapes.Ellipse { Width = 64, Height = 64, Fill = new SolidColorBrush(Color.FromArgb(0x33, 0x22, 0xD3, 0xEE)), Opacity = 0 };
        var mic = new Grid { Width = 72, Height = 72, Margin = new Thickness(10, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = "Нажмите и говорите без имени" };
        mic.Children.Add(_ring);
        mic.Children.Add(new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(28),
            Background = new LinearGradientBrush(Color.FromRgb(0x22, 0xD3, 0xEE), Color.FromRgb(0x63, 0x66, 0xF1), 45),
            Child = new TextBlock { Text = "🎤", FontSize = 24, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        });
        mic.MouseLeftButtonUp += (_, _) => _c.Voice?.OpenCommandWindow();

        var attach = K.Btn("🖼", PickImage, tip: "Выбрать картинку (можно перетащить или вставить Ctrl+V)");
        var send = K.Btn("➤", Send, tip: "Отправить");
        attach.Margin = send.Margin = new Thickness(0);
        var bar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(attach, Dock.Left);
        DockPanel.SetDock(mic, Dock.Right);
        DockPanel.SetDock(send, Dock.Right);
        bar.Children.Add(attach);
        bar.Children.Add(mic);
        bar.Children.Add(send);
        bar.Children.Add(_input);

        var log = new ListBox { ItemsSource = _log, Height = 180, FontFamily = new FontFamily("Consolas"), FontSize = 12 };
        var details = new Expander
        {
            Header = "Настройка и журнал", Foreground = K.B("Muted"), Margin = new Thickness(0, 8, 0, 0),
            Content = K.Stack(_setup, log),
        };

        var grid = new Grid { AllowDrop = true, Background = Brushes.Transparent };
        foreach (var height in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto })
            grid.RowDefinitions.Add(new RowDefinition { Height = height });
        var header = K.Stack(_state, _voice, buttons);
        var rows = new UIElement[] { header, _scroll, _chips, bar, details };
        for (var i = 0; i < rows.Length; i++)
        {
            Grid.SetRow(rows[i], i);
            grid.Children.Add(rows[i]);
        }
        grid.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) Attach(files[0]);
        };
        Content = grid;

        foreach (var line in _c.Chat) Bubble(line);
        if (_c.Chat.Count == 0) Bubble(new ChatLine(false, "Привет! Позовите меня голосом, нажмите на микрофон или напишите."));
        ShowChips();

        foreach (var e in _c.Log.Snapshot().TakeLast(200)) _log.Insert(0, e.ToString());
        _c.Log.EntryAdded += e => Dispatcher.BeginInvoke(() =>
        {
            _log.Insert(0, e.ToString());
            while (_log.Count > 500) _log.RemoveAt(_log.Count - 1);
        });
        _c.ChatAdded += line => Dispatcher.BeginInvoke(() => Bubble(line));
        _c.ChatCleared += () => Dispatcher.BeginInvoke(() => { _chat.Children.Clear(); Bubble(new ChatLine(false, "Начали заново.")); });
        _c.StateChanged += _ => Dispatcher.BeginInvoke(Refresh);
        _c.Message += (text, _) => Dispatcher.BeginInvoke(() =>
        {
            Refresh();
            if (JarvisController.IsProgress(text)) _state.Text = text;
        });
        _c.MicLevel += db => Dispatcher.BeginInvoke(() =>
        {
            if (!IsVisible) return;
            var level = Math.Clamp((db + 55) / 40, 0, 1);
            _ring.Opacity = level > 0.05 ? 1 : 0;
            _ring.Width = _ring.Height = 60 + 12 * level;
        });
    }

    private void Bubble(ChatLine line)
    {
        var text = new TextBox
        {
            // TextBox только для чтения — чтобы ответ можно было выделить и скопировать.
            Text = line.Text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 15, MaxWidth = 620,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Margin = new Thickness(0), Padding = new Thickness(0),
        };
        _chat.Children.Add(new Border
        {
            Child = text,
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 8, 0, 0),
            Background = line.Mine ? new SolidColorBrush(Color.FromRgb(0x2B, 0x35, 0x76)) : K.B("Panel2"),
            HorizontalAlignment = line.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        });
        while (_chat.Children.Count > 80) _chat.Children.RemoveAt(0);
        _scroll.ScrollToEnd();
    }

    private void ShowChips()
    {
        _chips.Children.Clear();
        if (_picture is null)
        {
            _chips.Children.Add(K.Btn("Что на экране?", () => _ = AskScreen("Коротко объясни, что сейчас на экране.")));
            _chips.Children.Add(K.Btn("Реши задачу с экрана", () => _ = AskScreen("Реши по шагам задачу с экрана.")));
            _chips.Children.Add(K.Btn("Который час", () => Command("сколько времени")));
            _chips.Children.Add(K.Btn("Расскажи шутку", () => Command("расскажи короткую шутку")));
            return;
        }
        _chips.Children.Add(new TextBlock { Text = "Картинка прикреплена:", Margin = new Thickness(0, 7, 10, 0) });
        _chips.Children.Add(K.Btn("Объясни", () => AskPicture("Коротко объясни, что это и что это значит.")));
        _chips.Children.Add(K.Btn("Реши по шагам", () => AskPicture("Реши по шагам.")));
        _chips.Children.Add(K.Btn("Переведи", () => AskPicture("Переведи на русский.")));
        _chips.Children.Add(K.Btn("Что написано", () => AskPicture("Перескажи, что здесь написано.")));
        _chips.Children.Add(K.Btn("✕ Убрать", () => { _picture = null; ShowChips(); }));
    }

    private void Command(string text) => _ = _c.HandleCommandTextAsync(text, fromVoice: false);

    private void Send()
    {
        var text = _input.Text.Trim();
        if (text.Length == 0) return;
        _input.Clear();
        if (_picture is null) Command(text);
        else AskPicture(text);
    }

    private void AskPicture(string question)
    {
        var picture = _picture;
        if (picture is null) return;
        _picture = null;
        ShowChips();
        _ = _c.AskImageAsync(picture, question, "[картинка] " + question);
    }

    private async Task AskScreen(string question)
    {
        var window = Window.GetWindow(this);
        byte[] shot;
        try
        {
            // Окно программы прячем, чтобы на снимке был экран под ним.
            if (window is not null) window.WindowState = WindowState.Minimized;
            await Task.Delay(500);
            shot = ScreenShot.CaptureJpeg(2560);
        }
        catch (Exception ex)
        {
            _c.Log.Error($"Снимок экрана: {ex.Message}");
            return;
        }
        finally
        {
            if (window is not null) window.WindowState = WindowState.Normal;
        }
        await _c.AskImageAsync(shot, question, question);
    }

    private void PickImage()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Картинки|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|Все файлы|*.*" };
        if (dialog.ShowDialog() == true) Attach(dialog.FileName);
    }

    private void Attach(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 30 * 1024 * 1024) { Bubble(new ChatLine(false, "Картинка слишком большая.")); return; }
            Attach(File.ReadAllBytes(path));
        }
        catch (Exception ex)
        {
            Bubble(new ChatLine(false, $"Не получилось открыть картинку: {ex.Message}"));
        }
    }

    private void Attach(byte[] bytes)
    {
        try
        {
            var preview = new BitmapImage();
            preview.BeginInit();
            preview.CacheOption = BitmapCacheOption.OnLoad;
            preview.DecodePixelWidth = 320;
            preview.StreamSource = new MemoryStream(bytes);
            preview.EndInit();
            _picture = bytes;
            _chat.Children.Add(new Image { Source = preview, MaxHeight = 220, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) });
            _scroll.ScrollToEnd();
            ShowChips();
        }
        catch (Exception)
        {
            Bubble(new ChatLine(false, "Это не похоже на картинку."));
        }
    }

    private bool PasteImage()
    {
        try
        {
            if (!Clipboard.ContainsImage() || Clipboard.GetImage() is not { } source) return false;
            var encoder = new PngBitmapEncoder();
            // Без прозрачности: у некоторых снимков из буфера она делает картинку пустой.
            encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0)));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            Attach(stream.ToArray());
            return true;
        }
        catch (Exception ex)
        {
            _c.Log.Warn($"Буфер обмена: {ex.Message}");
            return false;
        }
    }

    public void OnShown() => Refresh();

    private void Refresh()
    {
        _state.Text = _c.State.ToRussian();
        _voice.Text = _c.VoiceStatus;
        _pause.Content = _c.Stop.Pause.IsPaused ? "Продолжить" : "Пауза";
        _disable.Content = _c.IsDisabled ? "Включить голос" : "Отключить голос";
        var notes = new List<string>();
        var model = _c.ValidateActiveModel();
        if (model is not null) notes.Add($"• Модель распознавания: {model}. Запустите scripts\\install-models.cmd или см. docs\\VOICE.md.");
        if (_c.Settings.Current.SpeechEngine == SpeechEngineKind.PocketSphinx && !File.Exists(Path.Combine(AppContext.BaseDirectory, "pocketsphinx.dll"))) notes.Add("• Рядом с JARVIS.exe нет pocketsphinx.dll — голосовое распознавание PocketSphinx недоступно (см. docs\\BUILD.md).");
        if (!_c.Tts.HasRussianVoice) notes.Add("• " + _c.Tts.StatusMessage);
        if (!_c.Vision.OcrAvailable) notes.Add($"• OCR: {_c.Vision.OcrStatus}");
        if (!_c.Catalog.IsInitialized) notes.Add("• Идёт первичный поиск программ…");
        _setup.Text = notes.Count == 0 ? "Все компоненты на месте." : "Что нужно настроить:\n" + string.Join("\n", notes);
    }
}
