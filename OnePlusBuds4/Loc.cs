using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using TextBox = System.Windows.Controls.TextBox;

namespace OnePlusBuds4;

/// <summary>Russian / English UI. Auto-detects the system language; can be toggled from the tray menu.</summary>
public static class Loc
{
    public static bool Ru { get; private set; } =
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase);

    static readonly string CfgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OnePlusBuds");
    static readonly string CfgFile = Path.Combine(CfgDir, "lang.txt");

    static Loc()
    {
        try { if (File.Exists(CfgFile)) Ru = File.ReadAllText(CfgFile).Trim().Equals("ru", StringComparison.OrdinalIgnoreCase); } catch { }
    }

    public static void Set(bool ru)
    {
        Ru = ru;
        try { Directory.CreateDirectory(CfgDir); File.WriteAllText(CfgFile, ru ? "ru" : "en"); } catch { }
    }

    static readonly Dictionary<string, string> RuMap = new()
    {
        // Buttons, tabs, labels
        ["ANC"] = "ANC", ["Adaptive"] = "Адаптивный", ["Auto"] = "Авто", ["Auto-scroll"] = "Автопрокрутка",
        ["Balanced"] = "Баланс", ["Bass"] = "Бас", ["Bold"] = "Яркий", ["Clear Vocals"] = "Чистый вокал",
        ["Connect"] = "Подключить", ["Create / Apply Custom EQ"] = "Создать / применить свой EQ", ["Delete"] = "Удалить",
        ["DynAudio"] = "DynAudio", ["High"] = "Высокий", ["Left"] = "Левый", ["Low"] = "Низкий", ["Mid"] = "Средний",
        ["Moderate"] = "Средний", ["Off"] = "Выкл", ["Right"] = "Правый", ["Select"] = "Выбрать", ["Send Hex"] = "Отправить HEX",
        ["Serenade"] = "Серенада", ["Start minimized with Windows"] = "Запускать свёрнутым с Windows",
        ["Transparency"] = "Прозрачность", ["📋 Copy All"] = "📋 Копировать всё", ["✓ Copied!"] = "✓ Скопировано!",
        ["📟 Log"] = "📟 Лог", ["🔍 Probe Features"] = "🔍 Поиск функций", ["Probing..."] = "Поиск...", ["🗑 Clear"] = "🗑 Очистить",
        ["(with AI assistance)"] = "(при помощи ИИ)", ["About"] = "О программе", ["Battery: —"] = "Батарея: —",
        ["CUSTOM EQ"] = "СВОЙ ЭКВАЛАЙЗЕР", ["Connecting…"] = "Подключение…", ["Developed by Thomaspatrick14"] = "Автор: Thomaspatrick14",
        ["Device"] = "Устройство", ["Double-tap"] = "Двойное касание", ["EARBUD CONTROLS"] = "УПРАВЛЕНИЕ НАУШНИКАМИ",
        ["EQ — SOUND MASTER"] = "EQ — SOUND MASTER", ["Live Bluetooth RFCOMM Packet Monitor"] = "Монитор пакетов Bluetooth RFCOMM",
        ["OnePlus Buds — Live Packet Monitor"] = "OnePlus Buds — Монитор пакетов",
        ["Long touch & hold"] = "Долгое удержание", ["My EQ"] = "Мой EQ", ["NOISE CONTROL"] = "ШУМОПОДАВЛЕНИЕ",
        ["Noise Cancellation"] = "Шумоподавление", ["OnePlus Buds Controller"] = "OnePlus Buds — управление",
        ["Packets: 0"] = "Пакетов: 0", ["Packets"] = "Пакетов", ["Single-tap"] = "Одно касание", ["Slide"] = "Свайп", ["Slot"] = "Слот",
        ["Touch & hold"] = "Удержание", ["Triple-tap"] = "Тройное касание", ["WHEN NOT ON A CALL"] = "ВНЕ ЗВОНКА",
        ["WHEN ON A CALL"] = "ВО ВРЕМЯ ЗВОНКА", ["— OnePlus Buds"] = "— OnePlus Buds",
        ["Close"] = "Закрыть", ["Minimize"] = "Свернуть",
        ["Launch automatically into system tray when you log in to Windows"] = "Запускать в трее при входе в Windows",
        ["Open Live Bluetooth Packet Monitor"] = "Открыть монитор пакетов Bluetooth",
        ["Pick a paired device, or type/paste a MAC"] = "Выберите сопряжённое устройство или введите MAC",
        ["Scan function codes 0x01..0x35 and feature switches to discover all supported earbud features"] = "Перебрать коды функций 0x01..0x35 и переключатели, чтобы найти все функции наушников",
        ["Type hex bytes to send (e.g. AA 07 00 00 01 01 00 00 00)"] = "Введите байты в HEX (например AA 07 00 00 01 01 00 00 00)",

        // Gesture actions & labels
        ["Play / Pause"] = "Пуск / Пауза", ["None"] = "Нет", ["Next track"] = "Следующий трек",
        ["Previous track"] = "Предыдущий трек", ["Voice Assistant"] = "Голосовой помощник",
        ["Volume control"] = "Громкость", ["Noise control"] = "Шумоподавление",
        ["Answer / End call"] = "Ответить / завершить", ["Decline call"] = "Отклонить звонок",
        ["Call Double-tap"] = "Звонок: двойное касание", ["Call Long touch"] = "Звонок: долгое удержание",

        // Command labels
        ["ANC on"] = "ANC включён", ["ANC off"] = "ANC выключен",
        ["ANC High"] = "ANC: высокий", ["ANC Moderate"] = "ANC: средний", ["ANC Low"] = "ANC: низкий", ["ANC Auto"] = "ANC: авто",
        ["EQ Balanced"] = "EQ: баланс", ["EQ Clear Vocals"] = "EQ: чистый вокал", ["EQ Bass"] = "EQ: бас",
        ["EQ Bold"] = "EQ: яркий", ["EQ Serenade"] = "EQ: серенада", ["EQ DynAudio"] = "EQ: DynAudio",
        ["BassWave off"] = "BassWave выключен",

        // Dynamic strings, tray & notifications
        ["Battery"] = "Батарея", ["Worn"] = "В ушах", ["Not worn"] = "Не в ушах", ["Show"] = "Показать", ["Exit"] = "Выход",
        ["Start with Windows"] = "Запускать с Windows", ["Not connected"] = "Нет подключения",
        ["Select a device and press Connect"] = "Выберите устройство и нажмите «Подключить»",
        ["Pick a device or type a MAC, then Connect"] = "Выберите устройство или введите MAC, затем «Подключить»",
        ["No paired OnePlus Buds found — pair in Windows Bluetooth settings or paste MAC"] = "Сопряжённые наушники не найдены — выполните сопряжение в настройках Bluetooth или введите MAC",
        ["Pick a device or type a MAC first"] = "Сначала выберите устройство или введите MAC",
        ["Waiting for earbuds to connect…"] = "Ожидание подключения наушников…",
        ["Waiting for earbuds to connect to Windows…"] = "Ожидание подключения наушников к Windows…",
        ["Earbuds unavailable — press Connect to retry."] = "Наушники недоступны — нажмите «Подключить».",
        ["Connected"] = "Подключено", ["Connected successfully"] = "Успешно подключено",
        ["Disconnected"] = "Отключены", ["Last battery"] = "Последний заряд",
        ["Bluetooth connection lost."] = "Bluetooth-соединение потеряно.",
        ["Language"] = "Язык", ["Charging"] = "Зарядка", ["Case"] = "Кейс",
        ["Noise cancellation"] = "Шумоподавление", ["Transparency mode"] = "Режим прозрачности",
        ["Noise control off"] = "Шумоподавление выключено", ["Adaptive mode"] = "Адаптивный режим",

        // PacketLog dialogs
        ["Not connected to earbuds."] = "Нет подключения к наушникам.",
        ["Invalid hex string (must have an even number of hex characters)."] = "Неверная HEX-строка (нужно чётное число HEX-символов).",
        ["Hex Error"] = "Ошибка HEX", ["Send Error"] = "Ошибка отправки",
        ["Clipboard"] = "Буфер обмена", ["Probe"] = "Поиск функций",
        ["Connect to earbuds first before probing."] = "Сначала подключите наушники.",
        ["Failed to copy to clipboard"] = "Не удалось скопировать в буфер обмена",
        ["Failed to send hex"] = "Не удалось отправить HEX",
    };

    public static string T(string s) => Ru && RuMap.TryGetValue(s, out var r) ? r : s;

    static readonly Regex RxSlotEmptyCreate = new(@"^Slot (\d+) is empty — create an EQ first$", RegexOptions.Compiled);
    static readonly Regex RxSlotEmptyDelete = new(@"^Slot (\d+) is empty — nothing to delete$", RegexOptions.Compiled);
    static readonly Regex RxCreateEq = new(@"^Create EQ '(.+)'$", RegexOptions.Compiled);
    static readonly Regex RxSelectEq = new(@"^Select EQ '(.+)' \(slot (\d+)\)$", RegexOptions.Compiled);
    static readonly Regex RxDeleteEq = new(@"^Delete EQ '(.+)' \(slot (\d+)\)$", RegexOptions.Compiled);
    static readonly Regex RxBassOn = new(@"^BassWave on \((.+)\)$", RegexOptions.Compiled);
    static readonly Regex RxGesture = new(@"^(Left|Right) (.+) -> (.+)$", RegexOptions.Compiled);

    static string TranslateLabel(string s)
    {
        if (RuMap.TryGetValue(s, out var r)) return r;
        var m = RxCreateEq.Match(s);
        if (m.Success) return $"Создать EQ «{m.Groups[1].Value}»";
        m = RxSelectEq.Match(s);
        if (m.Success) return $"Выбрать EQ «{m.Groups[1].Value}» (слот {m.Groups[2].Value})";
        m = RxDeleteEq.Match(s);
        if (m.Success) return $"Удалить EQ «{m.Groups[1].Value}» (слот {m.Groups[2].Value})";
        m = RxBassOn.Match(s);
        if (m.Success) return $"BassWave включён ({m.Groups[1].Value})";
        m = RxGesture.Match(s);
        if (m.Success) return $"{T(m.Groups[1].Value)}: {T(m.Groups[2].Value)} → {T(m.Groups[3].Value)}";
        return s;
    }

    /// <summary>Translate status-line sentences that embed a MAC / label.</summary>
    public static string Status(string s)
    {
        if (!Ru || string.IsNullOrEmpty(s)) return s;
        if (RuMap.TryGetValue(s, out var r)) return r;

        const string pConnecting = "Connecting to ";
        if (s.StartsWith(pConnecting, StringComparison.Ordinal)) return "Подключение к " + s[pConnecting.Length..];
        const string pConnected = "Connected to ";
        if (s.StartsWith(pConnected, StringComparison.Ordinal)) return "Подключено к " + s[pConnected.Length..];
        const string pReconnecting = "Reconnecting to ";
        if (s.StartsWith(pReconnecting, StringComparison.Ordinal)) return "Переподключение к " + s[pReconnecting.Length..];
        const string pWaitingErr = "Waiting for earbuds to connect… (";
        if (s.StartsWith(pWaitingErr, StringComparison.Ordinal)) return "Ожидание подключения наушников… (" + s[pWaitingErr.Length..];

        var m = RxSlotEmptyCreate.Match(s);
        if (m.Success) return $"Слот {m.Groups[1].Value} пуст — сначала создайте EQ";
        m = RxSlotEmptyDelete.Match(s);
        if (m.Success) return $"Слот {m.Groups[1].Value} пуст — удалять нечего";

        if (s.EndsWith(" ✓", StringComparison.Ordinal))
            return TranslateLabel(s[..^2]) + " ✓";

        const string pFailedErr = " failed (error ";
        int i = s.IndexOf(pFailedErr, StringComparison.Ordinal);
        if (i > 0)
            return TranslateLabel(s[..i]) + " — ошибка (" + s[(i + pFailedErr.Length)..].TrimEnd(')') + ")";

        const string pFailedMsg = " failed: ";
        int j = s.IndexOf(pFailedMsg, StringComparison.Ordinal);
        if (j > 0)
            return TranslateLabel(s[..j]) + " — ошибка: " + s[(j + pFailedMsg.Length)..];

        if (s.EndsWith("…", StringComparison.Ordinal))
            return TranslateLabel(s[..^1]) + "…";

        return TranslateLabel(s);
    }

    // ── Tree translation (keeps the English original so the language can be toggled back) ──
    static readonly ConditionalWeakTable<DependencyObject, Dictionary<string, string>> Orig = new();

    static void Swap(DependencyObject o, string key, string? cur, Action<string> set)
    {
        if (string.IsNullOrEmpty(cur) && !(Orig.TryGetValue(o, out var d0) && d0.ContainsKey(key))) return;
        var d = Orig.GetOrCreateValue(o);
        if (!d.TryGetValue(key, out var en))
        {
            en = cur!;
            // only remember strings we know; anything else (live data) is left alone
            if (!RuMap.ContainsKey(en)) return;
            d[key] = en;
        }
        set(T(en));
    }

    public static void Apply(DependencyObject root) => Apply(root, new HashSet<DependencyObject>());

    static void Apply(DependencyObject root, HashSet<DependencyObject> seen)
    {
        if (!seen.Add(root)) return;

        if (root is TextBlock tb
            && !BindingOperations.IsDataBound(tb, TextBlock.TextProperty)
            && (tb.Inlines.Count == 0 || (tb.Inlines.Count == 1 && tb.Inlines.FirstInline is Run)))
            Swap(tb, "T", tb.Text, v => tb.Text = v);

        if (root is ContentControl cc
            && !BindingOperations.IsDataBound(cc, ContentControl.ContentProperty)
            && cc.Content is string s)
            Swap(cc, "C", s, v => cc.Content = v);

        if (root is TextBox tbox
            && !tbox.IsReadOnly
            && !BindingOperations.IsDataBound(tbox, TextBox.TextProperty)
            && (tbox.Text == "My EQ" || tbox.Text == RuMap["My EQ"]))
            tbox.Text = T("My EQ");

        if (root is FrameworkElement fe
            && !BindingOperations.IsDataBound(fe, FrameworkElement.ToolTipProperty)
            && fe.ToolTip is string tt)
            Swap(fe, "TT", tt, v => fe.ToolTip = v);

        if (root is Window w
            && !BindingOperations.IsDataBound(w, Window.TitleProperty))
            Swap(w, "W", w.Title, v => w.Title = v);

        // Walk only the logical tree: works before Show(), includes Collapsed panels,
        // and never touches internal ControlTemplate elements or data-bound visuals.
        foreach (var c in LogicalTreeHelper.GetChildren(root))
            if (c is DependencyObject dc) Apply(dc, seen);
    }
}
