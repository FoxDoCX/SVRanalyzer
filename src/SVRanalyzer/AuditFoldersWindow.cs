using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SVRanalyzer.Engine;
using SVRanalyzer.Models;

namespace SVRanalyzer;

public sealed class AuditFoldersWindow : Window
{
    private readonly ObservableCollection<AuditedFolderItem> _folders;
    private readonly Func<CleanupContext> _createContext;
    private readonly Func<bool> _isWhatIf;
    private readonly Action<string> _log;
    private readonly ListBox _list;
    private readonly TextBlock _summary;
    private bool _busy;

    public AuditFoldersWindow(
        IEnumerable<AuditedFolderHit> hits,
        Func<CleanupContext> createContext,
        Func<bool> isWhatIf,
        Action<string> log)
    {
        _createContext = createContext;
        _isWhatIf = isWhatIf;
        _log = log;

        _folders = new ObservableCollection<AuditedFolderItem>(
            hits.OrderByDescending(h => h.SizeBytes)
                .Select(h => new AuditedFolderItem
                {
                    Path = h.Path,
                    SizeBytes = h.SizeBytes,
                    Category = h.Category,
                    Note = h.Note,
                    CanClear = h.CanClear,
                    IsSelected = h.CanClear && h.SizeBytes > 0
                }));

        Title = "Папки после аудита";
        Width = 920;
        Height = 640;
        MinWidth = 720;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x13, 0x26));
        Foreground = new SolidColorBrush(Color.FromRgb(0xDA, 0xE2, 0xFD));

        var root = new DockPanel { Margin = new Thickness(16) };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var clearSelected = new Button
        {
            Content = "Очистить",
            Width = 120,
            Height = 36,
            Margin = new Thickness(0, 0, 8, 0),
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81)),
            Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0x38, 0x24)),
            FontWeight = FontWeights.Bold,
            BorderThickness = new Thickness(0)
        };
        var clearAll = new Button
        {
            Content = "Очистить все",
            Width = 140,
            Height = 36,
            Margin = new Thickness(0, 0, 8, 0),
            Background = new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x07)),
            Foreground = Brushes.White,
            FontWeight = FontWeights.Bold,
            BorderThickness = new Thickness(0)
        };
        var close = new Button
        {
            Content = "Закрыть",
            Width = 100,
            Height = 36,
            Background = new SolidColorBrush(Color.FromRgb(0x2D, 0x34, 0x49)),
            Foreground = new SolidColorBrush(Color.FromRgb(0xDA, 0xE2, 0xFD)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3C, 0x4A, 0x42)),
            BorderThickness = new Thickness(1)
        };
        clearSelected.Click += async (_, _) => await ClearAsync(selectedOnly: true).ConfigureAwait(true);
        clearAll.Click += async (_, _) => await ClearAsync(selectedOnly: false).ConfigureAwait(true);
        close.Click += (_, _) => Close();
        buttons.Children.Add(clearSelected);
        buttons.Children.Add(clearAll);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        header.Children.Add(new TextBlock
        {
            Text = "Проверенные папки",
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x4E, 0xDE, 0xA3))
        });
        header.Children.Add(new TextBlock
        {
            Text = "Отметьте папки и нажмите «Очистить», либо «Очистить все» для всех доступных. " +
                   "WinSxS и Installer без галочки (опасно чистить напрямую — только через DISM / не трогать).",
            Margin = new Thickness(0, 4, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(0xBB, 0xCA, 0xBF)),
            TextWrapping = TextWrapping.Wrap
        });
        _summary = new TextBlock
        {
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(0xBB, 0xCA, 0xBF)),
            FontFamily = new FontFamily("Cascadia Mono, Consolas")
        };
        header.Children.Add(_summary);

        var selectRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var selAll = new Button { Content = "Выбрать все", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 4, 10, 4) };
        var selNone = new Button { Content = "Снять все", Padding = new Thickness(10, 4, 10, 4) };
        StyleGhost(selAll);
        StyleGhost(selNone);
        selAll.Click += (_, _) =>
        {
            foreach (var f in _folders.Where(x => x.CanClear)) f.IsSelected = true;
            RefreshSummary();
        };
        selNone.Click += (_, _) =>
        {
            foreach (var f in _folders) f.IsSelected = false;
            RefreshSummary();
        };
        selectRow.Children.Add(selAll);
        selectRow.Children.Add(selNone);
        header.Children.Add(selectRow);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        _list = new ListBox
        {
            ItemsSource = _folders,
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x3C, 0x4A, 0x42)),
            Background = new SolidColorBrush(Color.FromRgb(0x06, 0x0E, 0x20)),
            Padding = new Thickness(4)
        };
        _list.ItemContainerStyle = new Style(typeof(ListBoxItem))
        {
            Setters =
            {
                new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(FocusableProperty, false)
            }
        };
        _list.ItemTemplate = BuildItemTemplate();
        root.Children.Add(_list);

        Content = root;
        RefreshSummary();
    }

    private static void StyleGhost(Button b)
    {
        b.Background = new SolidColorBrush(Color.FromRgb(0x06, 0x0E, 0x20));
        b.Foreground = new SolidColorBrush(Color.FromRgb(0xDA, 0xE2, 0xFD));
        b.BorderBrush = new SolidColorBrush(Color.FromRgb(0x3C, 0x4A, 0x42));
        b.BorderThickness = new Thickness(1);
    }

    private DataTemplate BuildItemTemplate()
    {
        var factory = new FrameworkElementFactory(typeof(Border));
        factory.SetValue(Border.PaddingProperty, new Thickness(10, 8, 10, 8));
        factory.SetValue(Border.MarginProperty, new Thickness(0, 0, 0, 4));
        factory.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        factory.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0x3C, 0x4A, 0x42)));
        factory.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        factory.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0x13, 0x1B, 0x2E)));

        var grid = new FrameworkElementFactory(typeof(Grid));
        var c0 = new FrameworkElementFactory(typeof(ColumnDefinition));
        c0.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Auto));
        var c1 = new FrameworkElementFactory(typeof(ColumnDefinition));
        c1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
        var c2 = new FrameworkElementFactory(typeof(ColumnDefinition));
        c2.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Auto));
        grid.AppendChild(c0);
        grid.AppendChild(c1);
        grid.AppendChild(c2);

        var cb = new FrameworkElementFactory(typeof(CheckBox));
        cb.SetBinding(CheckBox.IsCheckedProperty, new System.Windows.Data.Binding(nameof(AuditedFolderItem.IsSelected)) { Mode = System.Windows.Data.BindingMode.TwoWay });
        cb.SetBinding(UIElement.IsEnabledProperty, new System.Windows.Data.Binding(nameof(AuditedFolderItem.CanClear)));
        cb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        cb.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 12, 0));
        grid.AppendChild(cb);

        var stack = new FrameworkElementFactory(typeof(StackPanel));
        stack.SetValue(Grid.ColumnProperty, 1);

        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(AuditedFolderItem.Path)));
        title.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        title.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        title.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xDA, 0xE2, 0xFD)));
        stack.AppendChild(title);

        var meta = new FrameworkElementFactory(typeof(TextBlock));
        meta.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(AuditedFolderItem.Note)));
        meta.SetValue(TextBlock.MarginProperty, new Thickness(0, 2, 0, 0));
        meta.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xBB, 0xCA, 0xBF)));
        meta.SetValue(TextBlock.FontSizeProperty, 12.0);
        stack.AppendChild(meta);

        var status = new FrameworkElementFactory(typeof(TextBlock));
        status.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(AuditedFolderItem.Status)));
        status.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(AuditedFolderItem.StatusBrush)));
        status.SetValue(TextBlock.MarginProperty, new Thickness(0, 2, 0, 0));
        status.SetValue(TextBlock.FontSizeProperty, 12.0);
        stack.AppendChild(status);
        grid.AppendChild(stack);

        var right = new FrameworkElementFactory(typeof(StackPanel));
        right.SetValue(Grid.ColumnProperty, 2);
        right.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);

        var size = new FrameworkElementFactory(typeof(TextBlock));
        size.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(AuditedFolderItem.SizeText)));
        size.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Cascadia Mono, Consolas"));
        size.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0x4E, 0xDE, 0xA3)));
        size.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        right.AppendChild(size);

        var cat = new FrameworkElementFactory(typeof(TextBlock));
        cat.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(AuditedFolderItem.Category)));
        cat.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xBB, 0xCA, 0xBF)));
        cat.SetValue(TextBlock.FontSizeProperty, 11.0);
        cat.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        cat.SetValue(TextBlock.MarginProperty, new Thickness(0, 4, 0, 0));
        right.AppendChild(cat);
        grid.AppendChild(right);

        factory.AppendChild(grid);
        return new DataTemplate { VisualTree = factory };
    }

    private void RefreshSummary()
    {
        var clearable = _folders.Where(f => f.CanClear).ToList();
        var selected = clearable.Where(f => f.IsSelected).ToList();
        var total = selected.Sum(f => f.SizeBytes);
        _summary.Text =
            $"Доступно: {clearable.Count} · выбрано: {selected.Count} · ≈ {DirectoryCleaner.Format(total)}" +
            (_isWhatIf() ? " · режим WhatIf" : " · РЕАЛЬНОЕ УДАЛЕНИЕ");
    }

    private async Task ClearAsync(bool selectedOnly)
    {
        if (_busy) return;
        var targets = _folders
            .Where(f => f.CanClear && (!selectedOnly || f.IsSelected))
            .ToList();

        if (targets.Count == 0)
        {
            MessageBox.Show(this,
                selectedOnly ? "Не выбрано ни одной папки." : "Нет папок, доступных для очистки.",
                "Папки", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var whatIf = _isWhatIf();
        if (!whatIf)
        {
            var names = string.Join("\n• ", targets.Take(12).Select(t => t.Path));
            if (targets.Count > 12) names += $"\n… и ещё {targets.Count - 12}";
            var ok = MessageBox.Show(this,
                $"Удалить содержимое {targets.Count} папок?\n\n• {names}",
                selectedOnly ? "Очистить" : "Очистить все",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (ok != MessageBoxResult.Yes) return;
        }

        _busy = true;
        var cleaner = new DirectoryCleaner();
        var ctx = _createContext();
        long freed = 0;

        try
        {
            foreach (var folder in targets)
            {
                folder.Status = whatIf ? "проверка..." : "очистка...";
                folder.StatusBrush = new SolidColorBrush(Color.FromRgb(0x9A, 0x5B, 0x12));

                if (ctx.IsPathExcluded(folder.Path))
                {
                    folder.Status = "пропуск (whitelist)";
                    folder.StatusBrush = new SolidColorBrush(Color.FromRgb(0x9A, 0x5B, 0x12));
                    _log($"Пропуск whitelist: {folder.Path}");
                    continue;
                }

                var result = await Task.Run(() =>
                    cleaner.ClearContents(
                        folder.Path,
                        whatIf: whatIf,
                        excludePaths: ctx.ExcludePathsArray,
                        log: s => Dispatcher.Invoke(() => _log(s)))).ConfigureAwait(true);

                freed += result.FreedBytes;
                folder.Status = result.ExitCode == 0
                    ? (whatIf ? $"WhatIf · ≈ {DirectoryCleaner.Format(result.SizeBeforeBytes)}" : $"OK · {DirectoryCleaner.Format(result.FreedBytes)}")
                    : $"ошибка ({result.ExitCode})";
                folder.StatusBrush = result.ExitCode == 0
                    ? new SolidColorBrush(Color.FromRgb(0x4E, 0xDE, 0xA3))
                    : new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
            }

            _log($"Очистка папок: {(whatIf ? "WhatIf" : "APPLY")} · ≈ {DirectoryCleaner.Format(freed)}");
            MessageBox.Show(this,
                whatIf
                    ? $"Проверка завершена.\nМожно освободить ≈ {DirectoryCleaner.Format(freed)}"
                    : $"Очистка завершена.\nОсвобождено ≈ {DirectoryCleaner.Format(freed)}",
                "Папки", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
            RefreshSummary();
        }
    }
}
