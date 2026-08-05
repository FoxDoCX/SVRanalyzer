using System.Windows;
using System.Windows.Controls;

namespace SVRanalyzer;

public partial class HelpWindow : Window
{
    public HelpWindow()
    {
        Title = "Справка — SVRanalyzer";
        Width = 820;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = System.Windows.Media.Brushes.White;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 13;

        var root = new DockPanel { Margin = new Thickness(16) };

        var close = new Button
        {
            Content = "Закрыть",
            Width = 110,
            Height = 34,
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right
        };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);

        var box = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12),
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 12,
            Text = HelpText
        };
        root.Children.Add(box);
        Content = root;
    }

    private const string HelpText =
@"SVRanalyzer — кратко по операциям

Создатель: FoxDoC

ОБЩЕЕ
• Сначала включайте «Только проверка (WhatIf)».
• «Безопасный набор» / пресеты / «Оценить место».
• После «Аудит диска» — кнопка «Папки»: выборочная очистка найденных каталогов.
• «Очистить» — только отмеченные; «Очистить все» — все доступные папки.
• Метка C# — нативный движок; PS — PowerShell.
• «Планировщик» — создать ночную задачу Windows.
• Тихий режим: SVRanalyzer.exe --quiet --preset safe --whatif
• «Стоп задачи» / «АВАРИЙНЫЙ ВЫХОД».
• Логи/отчёты: C:\ProgramData\ServerCleanup\

АУДИТ
• Аудит диска — только отчёт, ничего не удаляет.

СИСТЕМА
• Кэш Windows Update — Download-кэш; при reboot pending не чистит.
• Старые журналы Windows — старше 30 дней, без dumps/WER по умолчанию.
• Журналы IIS/HTTPERR — старые логи, IIS не останавливается.
• Временные файлы — Temp старше 7 дней, активные пользователи пропускаются.

БРАУЗЕРЫ
• Chrome / Edge / Firefox / Yandex — только кэш.
• Браузеры по умолчанию НЕ закрываются; занятые профили пропускаются.

ОПАСНО
• Очередь печати — удалит ВСЕ текущие задания.
• AppX — только Windows 10/11, не для Server.

КОДЫ ЗАВЕРШЕНИЯ
0 успех · 1 частичные ошибки · 2 критическая · 3 нет прав
4 ОС не та · 5 отменено · 6 ждёт reboot · 7 уже запущено";
}
