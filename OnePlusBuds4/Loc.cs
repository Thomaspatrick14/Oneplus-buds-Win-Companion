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
        ["Balanced"] = "Сбалансированный", ["Bass"] = "Бас", ["Bold"] = "Насыщенный", ["Clear Vocals"] = "Чистый вокал",
        ["Connect"] = "Подключить", ["Disconnect"] = "Отключить", ["Create / Apply Custom EQ"] = "Создать / применить свой EQ", ["Delete"] = "Удалить",
        ["DynAudio"] = "Dynaudio", ["Dynaudio"] = "Dynaudio", ["High"] = "Высокий", ["Left"] = "Левый", ["Low"] = "Низкий", ["Mid"] = "Средний",
        ["Moderate"] = "Средний", ["Off"] = "Выкл", ["On"] = "Вкл", ["Right"] = "Правый", ["Select"] = "Выбрать", ["Send Hex"] = "Отправить HEX",
        ["Serenade"] = "Серенада", ["Start minimized with Windows"] = "Запускать свёрнутым с Windows",
        ["Transparency"] = "Прозрачность", ["Vocal enhancement"] = "Усиление речи",
        ["Less noise"] = "Меньше шума", ["Standard"] = "Стандартный", ["More noise"] = "Больше шума",
        ["Adaptive noise cancellation scope"] = "Диапазон адаптивного шумоподавления",
        ["📋 Copy All"] = "📋 Копировать всё", ["✓ Copied!"] = "✓ Скопировано!",
        ["📟 Log"] = "📟 Лог", ["🔍 Probe Features"] = "🔍 Поиск функций", ["Probing..."] = "Поиск...", ["🗑 Clear"] = "🗑 Очистить",
        ["(with AI assistance)"] = "(при помощи ИИ)", ["About"] = "О программе", ["Battery: —"] = "Батарея: —",
        ["CUSTOM EQ"] = "СВОЙ ЭКВАЛАЙЗЕР", ["CUSTOM EQ (10-BAND)"] = "СВОЙ ЭКВАЛАЙЗЕР (10 ПОЛОС)",
        ["Connecting…"] = "Подключение…", ["Developed by Thomaspatrick14"] = "Автор: Thomaspatrick14",
        ["Developed by Thomaspatrick14 & Tsifrokayf"] = "Авторы: Thomaspatrick14 и Tsifrokayf",
        ["Device"] = "Устройство", ["Double-tap"] = "Двойное касание", ["EARBUD CONTROLS"] = "УПРАВЛЕНИЕ НАУШНИКАМИ",
        ["EQ — SOUND MASTER"] = "EQ — SOUND MASTER", ["EQ"] = "Эквалайзер",
        ["SPATIAL AUDIO"] = "ПРОСТРАНСТВЕННОЕ АУДИО", ["Spatial Audio"] = "Пространственное аудио",
        ["Fixed"] = "Фиксированный", ["Head tracking"] = "Отслеживание головы",
        ["Spatial Audio: Off"] = "Пространственное аудио: Выкл",
        ["Spatial Audio: Fixed"] = "Пространственное аудио: Фиксированный",
        ["Spatial Audio: Head tracking"] = "Пространственное аудио: Отслеживание головы",
        ["SMART FEATURES"] = "УМНЫЕ ФУНКЦИИ", ["BUDS PRO 4 FEATURES"] = "ФУНКЦИИ BUDS PRO 4",
        ["DUAL CONNECTION"] = "ДВОЙНОЕ ПОДКЛЮЧЕНИЕ", ["Dual connection"] = "Двойное подключение",
        ["Connect to two devices simultaneously"] = "Подключение к двум устройствам",
        ["Audio active"] = "Воспроизведение", ["This PC"] = "Этот ПК",
        ["Conversation awareness"] = "Распознавание речи",
        ["Head motion"] = "Управление движениями головы",
        ["Nod: Answer · Shake: Decline"] = "Кивок: ответить · Поворот: отклонить",
        ["Shake: Answer · Nod: Decline"] = "Поворот: ответить · Кивок: отклонить",
        ["Head motion: Nod to answer"] = "Движения головы: кивок для ответа",
        ["Head motion: Shake to answer"] = "Движения головы: поворот для ответа",
        ["Sleep detection"] = "Определение сна",
        ["Voice commands"] = "Голосовые команды",
        ["Zen Mode Air"] = "Zen Mode Air",
        ["Game Mode (Low latency)"] = "Игровой режим (низкая задержка)", ["Game Mode"] = "Игровой режим",
        ["Hi-Res Audio (LHDC)"] = "Аудио высокого разрешения (LHDC)", ["Hi-Res Audio"] = "Hi-Res Audio",
        ["In-ear detection"] = "Определение ношения",
        ["Golden Sound"] = "Golden Sound",
        ["Personalized ANC"] = "Персональное шумоподавление",
        ["Auto volume"] = "Автогромкость",
        ["Monitors ambient noise and automatically adjusts volume for clear sound and hearing protection"] = "Отслеживает окружающий шум и автоматически подстраивает громкость для чёткого звука и защиты слуха",
        ["Swift Pair"] = "Быстрое сопряжение (Swift Pair)",
        ["Prompt tone volume"] = "Громкость системных сигналов",
        ["Find my earbuds"] = "Найти наушники", ["Ring earbuds"] = "Подать сигнал", ["Stop ringing"] = "Остановить сигнал",
        ["Ringing earbuds"] = "Сигнал поиска включён", ["Stopped ringing"] = "Сигнал поиска остановлен",
        ["Live Bluetooth RFCOMM Packet Monitor"] = "Монитор пакетов Bluetooth RFCOMM",
        ["OnePlus Buds — Live Packet Monitor"] = "OnePlus Buds — Монитор пакетов",
        ["Long touch & hold"] = "Долгое удержание", ["My EQ"] = "Мой EQ", ["NOISE CONTROL"] = "ШУМОПОДАВЛЕНИЕ",
        ["Noise Cancellation"] = "Шумоподавление", ["OnePlus Buds Controller"] = "OnePlus Buds — управление",
        ["Packets: 0"] = "Пакетов: 0", ["Packets"] = "Пакетов",
        ["Single-tap"] = "Одно касание", ["Slide"] = "Свайп", ["Slot"] = "Слот",
        ["Touch & hold"] = "Удержание", ["Triple-tap"] = "Тройное касание",
        ["Single pinch"] = "Одно сжатие", ["Double pinch"] = "Двойное сжатие", ["Triple pinch"] = "Тройное сжатие",
        ["Squeeze & hold"] = "Сжатие и удержание", ["Mute / Unmute mic"] = "Вкл / выкл микрофон",
        ["WHEN NOT ON A CALL"] = "ВНЕ ЗВОНКА", ["WHEN ON A CALL"] = "ВО ВРЕМЯ ЗВОНКА", ["— OnePlus Buds"] = "— OnePlus Buds",
        ["Close"] = "Закрыть", ["Minimize"] = "Свернуть", ["Settings"] = "Настройки", ["Done"] = "Готово", ["Preview popup"] = "Превью попапа",
        ["Launch automatically into system tray when you log in to Windows"] = "Запускать в трее при входе в Windows",
        ["Open Live Bluetooth Packet Monitor"] = "Открыть монитор пакетов Bluetooth",
        ["Pick a paired device, or type/paste a MAC"] = "Выберите сопряжённое устройство или введите MAC",
        ["Scan function codes 0x01..0x35 and feature switches to discover all supported earbud features"] = "Перебрать коды функций 0x01..0x35 и переключатели, чтобы найти все функции наушников",
        ["Type hex bytes to send (e.g. AA 07 00 00 01 01 00 00 00)"] = "Введите байты в HEX (например AA 07 00 00 01 01 00 00 00)",

        // Extended HeyMelody EQ presets
        ["Nature Balance"] = "Баланс природы", ["Classic"] = "Классика", ["Bass boost"] = "Усиление баса",
        ["Dynamic bass"] = "Динамичный бас", ["Gentle"] = "Мягкий", ["Bright & clear"] = "Яркий и чистый",
        ["Default"] = "По умолчанию", ["Dynaudio Simple"] = "Dynaudio Простой", ["Dynaudio Warm"] = "Dynaudio Тёплый",
        ["Dynaudio Punchy"] = "Dynaudio Динамичный", ["Dynaudio Original"] = "Оригинальный звук Dynaudio",
        ["Dynaudio Hi-Res"] = "Высокое разрешение Dynaudio", ["Dynaudio Bass"] = "Бас Dynaudio",
        ["Dynaudio Classic"] = "Классика Dynaudio", ["Dynaudio Vocal"] = "Вокал Dynaudio",
        ["Joe Hisaishi"] = "Дзё Хисаиси", ["Hans Zimmer"] = "Ханс Циммер", ["Enco X Classic"] = "Классика Enco X",
        ["Natural Inspiration"] = "Вдохновение природой", ["Pure Sound"] = "Чистый звук",
        ["Hi-Res Detail"] = "Высокая детализация", ["Thundering Bass"] = "Громовой бас",
        ["Punchy"] = "Динамичный", ["Spacious"] = "Просторный", ["Vibrant"] = "Живой",
        ["Clear & Crisp"] = "Чистый и чёткий", ["Crisp Highs"] = "Чёткие верхние частоты",
        ["Reno Dawn"] = "Reno Рассвет", ["Reno Sunrise"] = "Reno Восход", ["Reno Galaxy"] = "Reno Галактика",
        ["Galactic Monologue"] = "Галактический монолог",

        // Gesture actions & labels
        ["Play / Pause"] = "Пуск / Пауза", ["None"] = "Нет", ["Next track"] = "Следующий трек",
        ["Previous track"] = "Предыдущий трек", ["Voice Assistant"] = "Голосовой помощник",
        ["Volume control"] = "Громкость", ["Noise control"] = "Шумоподавление",
        ["Answer / End call"] = "Ответить / завершить", ["Decline call"] = "Отклонить звонок",
        ["Call Double-tap"] = "Звонок: двойное касание", ["Call Long touch"] = "Звонок: долгое удержание",
        ["Call Single pinch"] = "Звонок: одно сжатие", ["Call Double pinch"] = "Звонок: двойное сжатие",
        ["Call Triple pinch"] = "Звонок: тройное сжатие",

        // Command labels
        ["ANC on"] = "ANC включён", ["ANC off"] = "ANC выключен",
        ["ANC High"] = "ANC: высокий", ["ANC Moderate"] = "ANC: средний", ["ANC Low"] = "ANC: низкий", ["ANC Auto"] = "ANC: авто",
        ["EQ Balanced"] = "EQ: сбалансированный", ["EQ Clear Vocals"] = "EQ: чистый вокал", ["EQ Bass"] = "EQ: бас",
        ["EQ Bold"] = "EQ: насыщенный", ["EQ Serenade"] = "EQ: серенада", ["EQ DynAudio"] = "EQ: Dynaudio",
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
        ["10-Band EQ"] = "10-полосный EQ", ["Adaptive Pro"] = "Адаптивный Pro",

        // BlueCaster Hi-Res Audio & Codec integration
        ["HI-RES AUDIO & CODEC (BLUECASTER)"] = "HI-RES АУДИО И КОДЕК (BLUECASTER)",
        ["BlueCaster not running — Windows uses AAC/SBC"] = "BlueCaster не запущен — Windows использует AAC/SBC",
        ["Launch BlueCaster"] = "Запустить BlueCaster",
        ["Open BlueCaster"] = "Открыть BlueCaster",
        ["Create an audio profile for your earbuds in BlueCaster to control LHDC V5 / LDAC codecs here."] = "Создайте аудиопрофиль для наушников в BlueCaster, чтобы управлять кодеками LHDC V5 / LDAC отсюда.",
        ["Codec"] = "Кодек",
        ["Quality / Bitrate"] = "Качество / битрейт",
        ["Sample rate"] = "Частота дискретизации",
        ["Bit depth"] = "Разрядность",
        ["Adaptive Bitrate (ABR)"] = "Адаптивный битрейт (ABR)",
        ["LHDC V5 Low Latency"] = "LHDC V5 низкая задержка",
        ["Headset mic"] = "Микрофон гарнитуры",
        ["Apply & Stream"] = "Применить и запустить",
        ["Start Stream"] = "Запустить поток",
        ["Stop Stream"] = "Остановить поток",
        ["Unlock Hi-Res (LHDC 192 kHz)"] = "Разблокировать Hi-Res (LHDC 192 кГц)",
        ["Enables Hi-Res codec (0x041A) and LHDC switch (0x18) in earbud firmware"] = "Включает Hi-Res кодек (0x041A) и режим LHDC (0x18) в прошивке наушников",
        ["BlueCaster connecting…"] = "Подключение BlueCaster…",
        ["Adapter ready"] = "Адаптер готов",
        ["Adapter stopped"] = "Адаптер остановлен",
        ["Idle"] = "Ожидание",
        ["Connecting to BlueCaster…"] = "Подключение к BlueCaster…",
        ["BlueCaster connected ✓"] = "BlueCaster подключён ✓",
        ["BlueCaster not found — launch BlueCaster first"] = "BlueCaster не найден — сначала запустите BlueCaster",
        ["Launching BlueCaster…"] = "Запуск BlueCaster…",
        ["BlueCaster not installed — opened GitHub page"] = "BlueCaster не установлен — открыта страница GitHub",
        ["BlueCaster stream stopped ✓"] = "Поток BlueCaster остановлен ✓",
        ["BlueCaster stream started ✓"] = "Поток BlueCaster запущен ✓",
        ["BlueCaster"] = "BlueCaster",
        ["BlueCaster failed"] = "Ошибка BlueCaster",
        ["BlueCaster mic"] = "Микрофон BlueCaster",
        ["Start in background"] = "Запустить в фоне",
        ["Download BlueCaster (GitHub)"] = "Скачать BlueCaster (GitHub)",
        ["One click creates an audio profile and starts streaming to your earbuds."] = "В один клик создаст аудиопрофиль и запустит звук на наушники.",
        ["Connect audio"] = "Подключить звук",
        ["Disconnect audio"] = "Отключить звук",
        ["Connecting audio…"] = "Подключение звука…",
        ["Connecting audio (BlueCaster)…"] = "Подключение звука (BlueCaster)…",
        ["Resync audio stream"] = "Сбросить рассинхрон звука",
        ["Audio resynced ✓"] = "Синхронизация звука обновлена ✓",
        ["Mute / Unmute"] = "Выкл / вкл звук",
        ["Mic: Off"] = "Мик: Выкл",
        ["Mic: Auto"] = "Мик: Авто",
        ["Mic: On"] = "Мик: Вкл",
        ["Mic"] = "Мик",
        ["Set up headset mic output in BlueCaster (↗)"] = "Настройте виртуальный микрофон в BlueCaster (↗)",
        ["Advanced codec settings"] = "Тонкие настройки кодека",
        ["▸ Advanced codec settings"] = "▸ Тонкие настройки кодека",
        ["▾ Advanced codec settings"] = "▾ Тонкие настройки кодека",
        ["BlueCaster EQ"] = "Эквалайзер BlueCaster",
        ["Good"] = "Хорошее",
        ["Fair"] = "Среднее",
        ["Poor"] = "Плохое",
        ["PC busy"] = "ПК загружен",
        ["Ready to connect"] = "Готов к подключению",
        ["BlueCaster ready to start in background"] = "BlueCaster установлен — готов к фоновому запуску",
        ["Starting BlueCaster in background…"] = "Запуск BlueCaster в фоне…",
        ["Audio codec"] = "Аудиокодек",
        ["Reconnect"] = "Переподключить",

        // PacketLog dialogs
        ["Not connected to earbuds."] = "Нет подключения к наушникам.",
        ["Invalid hex string (must have an even number of hex characters)."] = "Неверная HEX-строка (нужно чётное число HEX-символов).",
        ["Hex Error"] = "Ошибка HEX", ["Send Error"] = "Ошибка отправки",
        ["Clipboard"] = "Буфер обмена", ["Probe"] = "Поиск функций",
        ["Connect to earbuds first before probing."] = "Сначала подключите наушники.",
        ["Failed to copy to clipboard"] = "Не удалось скопировать в буфер обмена",
        ["Failed to send hex"] = "Не удалось отправить HEX",

        // QuickBuds parity features (Fit Test, Golden Sound, Personalized ANC, Hold Cycle, Codecs, Extras)
        ["Colour"] = "Цвет",
        ["Active earbud codec"] = "Активный кодек наушников",
        ["Supported"] = "Поддерживаются",
        ["In case"] = "В кейсе",
        ["Case closed — waiting for earbuds…"] = "Кейс закрыт — ждём наушники…",
        ["Earbud may have fallen out"] = "Возможно, выпал наушник",
        ["Use Find My Earbuds if you cannot locate it."] = "Используйте «Найти наушники», если не можете его найти.",
        ["Long-press cycle modes"] = "Режимы при долгом удержании",
        ["Keep at least one mode in the hold cycle"] = "Оставьте хотя бы один режим в цикле удержания",
        ["Hold cycle updated"] = "Цикл удержания обновлён",
        ["DYNAMIC SOUND (3-BAND)"] = "ДИНАМИЧЕСКИЙ ЗВУК (3 ПОЛОСЫ)",
        ["Fall detection"] = "Обнаружение падения наушника",
        ["Alerts you with a sound and notification if an earbud falls out"] = "Подаёт звуковой сигнал и уведомление, если наушник выпал из уха",
        ["Wind noise reduction"] = "Подавление шума ветра",
        ["Vocal enhance"] = "Усиление голоса",
        ["Virtual bass"] = "Виртуальный бас",
        ["Game sound effects"] = "Игровые звуковые эффекты",
        ["Shooting games"] = "Шутеры",
        ["Racing"] = "Гонки",
        ["Mode"] = "Режим",
        ["Tap sensitivity"] = "Чувствительность касаний",
        ["Preferred device: Automatic"] = "Приоритетное устройство: Авто",
        ["Preferred device (click for Automatic)"] = "Приоритетное устройство (нажмите для Авто)",
        ["Set as preferred audio device"] = "Сделать приоритетным аудиоустройством",
        ["Calibration & diagnostics"] = "Калибровка и диагностика",
        ["Fit test"] = "Тест прилегания",
        ["Earbud fit test"] = "Тест прилегания амбушюр",
        ["Plays a brief test sound to check the acoustic seal of both ear tips. Wear both earbuds before starting."] = "Воспроизводит короткий тестовый сигнал для проверки герметичности амбушюр. Наденьте оба наушника перед началом.",
        ["Testing ear tip seal… keep still (~8s)"] = "Проверка прилегания амбушюр… не двигайтесь (~8 с)",
        ["Start fit test"] = "Начать тест",
        ["Stop"] = "Остановить",
        ["Measuring…"] = "Измерение…",
        ["Not tested"] = "Не проверялось",
        ["Running Fit Test"] = "Запуск теста прилегания",
        ["Fit test complete"] = "Тест прилегания завершён",
        ["Good fit"] = "Хорошее прилегание",
        ["Adjust earbud"] = "Поправьте наушник",
        ["Poor fit — try another ear tip"] = "Слабое прилегание — попробуйте другую насадку",
        ["Test inconclusive"] = "Результат не определён",
        ["Earbuds must be worn in both ears to run Fit Test"] = "Для теста прилегания оба наушника должны быть в ушах",
        ["Fit test timed out — ensure both earbuds are in ear"] = "Время теста истекло — убедитесь, что оба наушника в ушах",
        ["Golden Sound calibration"] = "Калибровка Golden Sound",
        ["Exact DSP biquad curve"] = "Точная DSP-кривая (biquad)",
        ["Estimated curve"] = "Расчётная кривая",
        ["Cancel"] = "Отмена",
        ["Saved hearing profiles"] = "Сохранённые профили слуха",
        ["active"] = "активен",
        ["Hearing test"] = "Тест слуха",
        ["Ear scan + hearing test"] = "Скан канала + тест слуха",
        ["Apply"] = "Применить",
        ["Calibration complete and applied to earbuds"] = "Калибровка завершена и применена к наушникам",
        ["Wear both earbuds in a quiet room. You will adjust 6 test tones per ear until each tone is barely audible."] = "Наденьте оба наушника в тихой комнате. Для каждого уха нужно настроить 6 частот так, чтобы сигнал был едва слышен.",
        ["Start calibration"] = "Начать калибровку",
        ["Step 1: Ear canal acoustic scan (~8s)…"] = "Шаг 1: акустическое сканирование ушного канала (~8 с)…",
        ["Stay still and keep both earbuds seated in your ears."] = "Не двигайтесь и держите оба наушника плотно в ушах.",
        ["Step"] = "Шаг",
        ["Drag the slider until you can just barely hear the pulsing tone in this ear:"] = "Двигайте ползунок, пока пульсирующий тон в этом ухе не станет едва слышным:",
        ["High test volume — lower the slider if uncomfortable"] = "Высокая громкость теста — снизьте ползунок при дискомфорте",
        ["Finish & apply"] = "Завершить и применить",
        ["I can barely hear it →"] = "Едва слышу →",
        ["Earbuds refused Golden Sound test — check that both earbuds are in ear"] = "Наушники отклонили тест Golden Sound — проверьте, что оба наушника в ушах",
        ["Test paused — keep both earbuds worn"] = "Тест приостановлен — не вынимайте наушники из ушей",
        ["Measures your ear canal acoustics to tailor Active Noise Cancellation depth. Wear both earbuds in a quiet place."] = "Измеряет акустику ушного канала для подстройки глубины шумоподавления. Наденьте оба наушника в тихом месте.",
        ["Calibrated profile stored on earbuds"] = "Калибровка сохранена в памяти наушников",
        ["No calibrated profile stored yet"] = "Калибровка ещё не выполнялась",
        ["Calibrating Personalized ANC… keep still for ~10s"] = "Калибровка персонального ANC… не двигайтесь (~10 с)",
        ["Run calibration"] = "Запустить калибровку",
        ["Apply stored"] = "Применить сохранённую",
        ["Personalized ANC test"] = "Тест персонального ANC",
        ["Applied Personalized ANC"] = "Применён персональный ANC",
        ["Stored Personalized ANC profile applied"] = "Сохранённый профиль персонального ANC применён",
        ["Personalized ANC calibration complete"] = "Калибровка персонального ANC завершена",
        ["Personalized ANC test inconclusive — adjust earbuds and retry"] = "Калибровка не завершена — поправьте наушники и повторите",
        ["Personalized ANC test refused — make sure both earbuds are worn"] = "Наушники отклонили калибровку — убедитесь, что оба наушника в ушах",
        ["Personalized ANC timed out — ensure both earbuds are worn"] = "Время калибровки истекло — убедитесь, что оба наушника в ушах",
        ["Calibration cancelled"] = "Калибровка отменена",
        ["Pure Bass"] = "Чистый бас",
        ["Clear Bass"] = "Чёткий бас",

        // Connection Popup Settings & BlueCaster RFCOMM status
        ["CONNECTION POPUP"] = "ОКНО ПРИ ПОДКЛЮЧЕНИИ",
        ["Connect popup"] = "Всплывающее окно при подключении",
        ["Show battery"] = "Показывать заряд",
        ["Earbud action HUD"] = "HUD при смене режима",
        ["Popup position"] = "Позиция окна",
        ["Bottom center"] = "Снизу по центру",
        ["Bottom right"] = "Снизу справа",
        ["Top center"] = "Сверху по центру",
        ["Theme"] = "Тема",
        ["Phone Popup"] = "Как на телефоне",
        ["HeyMelody 3D"] = "HeyMelody 3D",
        ["Glass"] = "Стекло",
        ["Aurora"] = "Аврора",
        ["Neon"] = "Неон",
        ["Island"] = "Островок",
        ["Minimal"] = "Минимал",
        ["Custom"] = "Своя тема",
        ["Choose image, video or HeyMelody .zip…"] = "Выбрать фото, видео или HeyMelody .zip…",
        ["Clear"] = "Очистить",
        ["Blur"] = "Размытие",
        ["Theme carousel"] = "Карусель тем",
        ["Rotation"] = "Смена темы",
        ["Every connection"] = "Каждое подключение",
        ["Every day"] = "Каждый день",
        ["Every week"] = "Каждую неделю",
        ["Pick at least 2 themes for the carousel"] = "Выберите хотя бы 2 темы для карусели",
        ["Preview"] = "Превью",
        ["Both"] = "Оба",
        ["Custom theme loaded ✓"] = "Своя тема загружена ✓",
        ["Could not find video or image inside .zip"] = "Внутри .zip не найдено видео или изображение",
        ["BlueCaster RFCOMM tunnel active ✓"] = "RFCOMM-туннель BlueCaster активен ✓",
        ["BlueCaster active (WinUSB) — start audio stream to connect earbud controls"] = "BlueCaster использует WinUSB — запустите поток, чтобы открыть настройки наушников",
        ["BlueCaster LE Audio active — switch profile to Classic A2DP for earbud controls"] = "В BlueCaster включён LE Audio — переключитесь на Classic A2DP для настроек наушников",
        ["BlueCaster RFCOMM not supported — update BlueCaster to 2.0.2-beta.10+"] = "Версия BlueCaster не поддерживает RFCOMM — обновите BlueCaster до 2.0.2-beta.10+",

        // HeyMelody Theme Store
        ["Theme store"] = "Магазин тем",
        ["Theme Store"] = "Магазин тем",
        ["Model"] = "Модель",
        ["Region"] = "Регион",
        ["All"] = "Все",
        ["Load"] = "Загрузить",
        ["Download all"] = "Скачать всё",
        ["Open folder"] = "Открыть папку",
        ["Popular catalogs"] = "Популярные каталоги",
        ["My earbuds"] = "Мои наушники",
        ["Loading themes…"] = "Загрузка тем…",
        ["No themes published for this model yet"] = "Для этой модели темы пока не опубликованы",
        ["No themes loaded"] = "Темы не загружены",
        ["Downloaded"] = "Скачано",
        ["night"] = "ночь",
        ["downloaded"] = "скачано",
        ["Preview only"] = "Только превью",
        ["Use"] = "Применить",
        ["Redo"] = "Заново",
        ["Download"] = "Скачать",
        ["Active pack"] = "Активная тема",
        ["Everything for this model is already downloaded"] = "Все темы для этой модели уже скачаны",
        ["OPPO published only 1 default theme for this model. Pick OPPO Enco X4 (14 themes) or Enco Free4 (7 themes) above — any theme can be applied to your earbuds!"] = "OPPO опубликовала для этой модели только 1 стандартную тему. Выберите выше OPPO Enco X4 (14 тем) или Enco Free4 (7 тем) — любую тему можно применить к вашим наушникам!",
        ["Browse OPPO Enco X4 (14)"] = "Открыть OPPO Enco X4 (14)",
        ["Default theme downloaded ✓"] = "Тема для наушников скачана автоматически ✓",
        ["Left earbud"] = "Левый наушник",
        ["Right earbud"] = "Правый наушник",
        ["Check for updates"] = "Проверить обновления",
        ["Checking…"] = "Проверка…",
        ["Update available"] = "Доступно обновление",
        ["Download update"] = "Скачать обновление",
        ["Up to date"] = "Актуальная версия",
        ["Dismiss"] = "Скрыть",
    };

    public static string T(string s) => Ru && RuMap.TryGetValue(s, out var r) ? r : s;

    static readonly Regex RxSlotEmptyCreate = new(@"^Slot (\d+) is empty — create an EQ first$", RegexOptions.Compiled);
    static readonly Regex RxSlotEmptyDelete = new(@"^Slot (\d+) is empty — nothing to delete$", RegexOptions.Compiled);
    static readonly Regex RxCreateEq = new(@"^Create EQ '(.+)'$", RegexOptions.Compiled);
    static readonly Regex RxSelectEq = new(@"^Select EQ '(.+)' \(slot (\d+)\)$", RegexOptions.Compiled);
    static readonly Regex RxDeleteEq = new(@"^Delete EQ '(.+)' \(slot (\d+)\)$", RegexOptions.Compiled);
    static readonly Regex RxBassOn = new(@"^BassWave on \((.+)\)$", RegexOptions.Compiled);
    static readonly Regex RxGesture = new(@"^(Left|Right) (.+) -> (.+)$", RegexOptions.Compiled);
    static readonly Regex RxSwitch = new(@"^(.+): (On|Off)$", RegexOptions.Compiled);
    static readonly Regex RxPromptVol = new(@"^Prompt volume: (\d+)%$", RegexOptions.Compiled);
    static readonly Regex RxTapSens = new(@"^Tap sensitivity: (\d+)$", RegexOptions.Compiled);
    static readonly Regex RxGameSound = new(@"^Game sound: (.+)$", RegexOptions.Compiled);
    static readonly Regex RxPrefDev = new(@"^Preferred device: (.+)$", RegexOptions.Compiled);
    static readonly Regex RxAppliedGolden = new(@"^Applied Golden Sound: (.+)$", RegexOptions.Compiled);
    static readonly Regex RxAdaptiveScope = new(@"^Adaptive · (.+)$", RegexOptions.Compiled);
    static readonly Regex RxEqColon = new(@"^EQ: (.+)$", RegexOptions.Compiled);
    static readonly Regex RxBcColon = new(@"^BlueCaster: (.+)$", RegexOptions.Compiled);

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
        m = RxSwitch.Match(s);
        if (m.Success) return $"{T(m.Groups[1].Value)}: {T(m.Groups[2].Value)}";
        m = RxPromptVol.Match(s);
        if (m.Success) return $"Громкость сигналов: {m.Groups[1].Value}%";
        m = RxTapSens.Match(s);
        if (m.Success) return $"Чувствительность касаний: {m.Groups[1].Value}";
        m = RxGameSound.Match(s);
        if (m.Success) return $"Игровой звук: {T(m.Groups[1].Value)}";
        m = RxPrefDev.Match(s);
        if (m.Success) return $"Приоритетное устройство: {m.Groups[1].Value}";
        m = RxAppliedGolden.Match(s);
        if (m.Success) return $"Применён Golden Sound: {m.Groups[1].Value}";
        m = RxAdaptiveScope.Match(s);
        if (m.Success) return $"Адаптивный · {T(m.Groups[1].Value)}";
        m = RxEqColon.Match(s);
        if (m.Success) return $"EQ: {T(m.Groups[1].Value)}";
        m = RxBcColon.Match(s);
        if (m.Success) return $"BlueCaster: {T(m.Groups[1].Value)}";
        return s;
    }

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
        const string pApplying = "Applying ";
        if (s.StartsWith(pApplying, StringComparison.Ordinal))
        {
            var rest = s[pApplying.Length..];
            return rest.EndsWith("…", StringComparison.Ordinal)
                ? "Применение " + TranslateLabel(rest[..^1]) + "…"
                : "Применение " + TranslateLabel(rest);
        }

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

    // ── Tree translation ──
    static readonly ConditionalWeakTable<DependencyObject, Dictionary<string, string>> Orig = new();

    static void Swap(DependencyObject o, string key, string? cur, Action<string> set)
    {
        if (string.IsNullOrEmpty(cur) && !(Orig.TryGetValue(o, out var d0) && d0.ContainsKey(key))) return;
        var d = Orig.GetOrCreateValue(o);
        if (!d.TryGetValue(key, out var en))
        {
            en = cur!;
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

        foreach (var c in LogicalTreeHelper.GetChildren(root))
            if (c is DependencyObject dc) Apply(dc, seen);
    }
}
