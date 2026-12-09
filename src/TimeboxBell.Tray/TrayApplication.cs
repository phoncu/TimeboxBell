using TimeboxBell.Core;
using Timer = System.Windows.Forms.Timer;

namespace TimeboxBell.Tray;

/// <summary>Ikona v oznamovací oblasti s menu: další zvonění, volba režimu, ukončení.</summary>
internal sealed class TrayApplication : ApplicationContext
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(5);

    private readonly BellSchedule _schedule;
    private readonly TimeProvider _timeProvider;
    private readonly BellRunner _runner;
    private readonly Func<IDisposable> _acquireKeepAwake;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Timer _timer;
    private readonly Dictionary<TrayMode, Icon> _icons =
        Enum.GetValues<TrayMode>().ToDictionary(mode => mode, TrayIcons.Create);

    private IDisposable? _keepAwake;

    /// <param name="acquireKeepAwake">
    /// Začne bránit uspání (výsledek se uvolní přes Dispose); při odmítnutí vyhodí <see cref="InvalidOperationException"/>.
    /// Volá se i uvolňuje ve vlákně UI.
    /// </param>
    public TrayApplication(TimeboxBellSettings settings, TimeProvider timeProvider, ISoundOutput output, Func<IDisposable> acquireKeepAwake)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _schedule = settings.Schedule;
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _acquireKeepAwake = acquireKeepAwake ?? throw new ArgumentNullException(nameof(acquireKeepAwake));

        var player = new BellPlayer(settings.Sounds, output);
        player.PlaybackFailed += OnPlaybackFailed;
        _runner = new BellRunner(new BellScheduler(_schedule, timeProvider), player);

        NextBellItem = new ToolStripMenuItem { Enabled = false };
        RingItem = new ToolStripMenuItem("Zvonit a nevypínat počítač", null, (_, _) => SetMode(TrayMode.RingAndKeepAwake));
        KeepAwakeOnlyItem = new ToolStripMenuItem("Jen nevypínat počítač (bez zvuku)", null, (_, _) => SetMode(TrayMode.KeepAwakeOnly));
        OffItem = new ToolStripMenuItem("Vypnuto (nezvonit, počítač se může uspat)", null, (_, _) => SetMode(TrayMode.Off));
        ExitItem = new ToolStripMenuItem("Ukončit", null, (_, _) => ExitThread());
        _menu = new ContextMenuStrip();
        _menu.Items.AddRange(
            [NextBellItem, new ToolStripSeparator(), RingItem, KeepAwakeOnlyItem, OffItem, new ToolStripSeparator(), ExitItem]);
        _menu.Opening += (_, _) => UpdateTexts();

        _notifyIcon = new NotifyIcon { ContextMenuStrip = _menu, Icon = _icons[Mode] };

        _timer = new Timer { Interval = (int)CheckInterval.TotalMilliseconds };
        _timer.Tick += (_, _) => Tick();

        UpdateTexts();
    }

    internal ToolStripMenuItem NextBellItem { get; }

    internal ToolStripMenuItem RingItem { get; }

    internal ToolStripMenuItem KeepAwakeOnlyItem { get; }

    internal ToolStripMenuItem OffItem { get; }

    internal ToolStripMenuItem ExitItem { get; }

    /// <summary>Po spuštění vždy zvoní a brání uspání; volba se neukládá.</summary>
    internal TrayMode Mode { get; private set; } = TrayMode.RingAndKeepAwake;

    internal bool IsKeepingAwake => _keepAwake is not null;

    internal string ToolTipText => _notifyIcon.Text;

    internal bool IsRunning => _timer.Enabled && _notifyIcon.Visible;

    /// <summary>Zobrazí ikonu, začne bránit uspání a spustí pravidelnou kontrolu rozvrhu.</summary>
    public void Start()
    {
        _notifyIcon.Visible = true;
        ApplyKeepAwake();
        _timer.Start();
    }

    /// <summary>Jedna kontrola rozvrhu (volá ji časovač; testy přímo).</summary>
    internal BellType? Tick()
    {
        var bell = _runner.Tick();
        UpdateTexts();
        return bell;
    }

    internal void ShowWarning(string message) =>
        _notifyIcon.ShowBalloonTip(10_000, "TimeboxBell", message, ToolTipIcon.Warning);

    protected override void ExitThreadCore()
    {
        _timer.Stop();
        _notifyIcon.Visible = false;
        ReleaseKeepAwake();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            ReleaseKeepAwake();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
            foreach (var icon in _icons.Values)
            {
                icon.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    private void SetMode(TrayMode mode)
    {
        Mode = mode;
        ApplyKeepAwake();
    }

    /// <summary>
    /// Sladí zvonění a blokování spánku s režimem. Zvonění se jen pozastaví, takže zameškaná zvonění se
    /// po návratu nepřehrají.
    /// </summary>
    private void ApplyKeepAwake()
    {
        _runner.IsPaused = Mode != TrayMode.RingAndKeepAwake;

        if (Mode == TrayMode.Off)
        {
            ReleaseKeepAwake();
        }
        else if (_keepAwake is null)
        {
            try
            {
                _keepAwake = _acquireKeepAwake();
            }
            catch (InvalidOperationException ex)
            {
                ShowWarning(Mode == TrayMode.RingAndKeepAwake
                    ? $"{ex.Message} Zvonit se bude, ale počítač se může uspat."
                    : $"{ex.Message} Počítač se může uspat.");
            }
        }

        UpdateTexts();
    }

    private void ReleaseKeepAwake()
    {
        _keepAwake?.Dispose();
        _keepAwake = null;
    }

    private void UpdateTexts()
    {
        var next = _schedule.GetNext(_timeProvider.GetLocalNow().DateTime);
        var nextText = next is null ? "Rozvrh je prázdný" : $"Další zvonění: {next.At:HH:mm} {Describe(next.Type)}";

        NextBellItem.Text = Mode switch
        {
            TrayMode.KeepAwakeOnly => $"Bez zvuku ({nextText.ToLowerInvariant()})",
            TrayMode.Off => $"Vypnuto ({nextText.ToLowerInvariant()})",
            _ => nextText,
        };
        RingItem.Checked = Mode == TrayMode.RingAndKeepAwake;
        KeepAwakeOnlyItem.Checked = Mode == TrayMode.KeepAwakeOnly;
        OffItem.Checked = Mode == TrayMode.Off;
        _notifyIcon.Icon = _icons[Mode];

        var sleep = IsKeepingAwake ? "PC se neuspí" : "PC se může uspat";
        var status = Mode switch
        {
            TrayMode.RingAndKeepAwake => $"zvoní, {sleep}",
            TrayMode.KeepAwakeOnly => $"bez zvuku, {sleep}",
            _ => "vypnuto",
        };
        var tip = $"TimeboxBell – {status}\n{nextText}";
        _notifyIcon.Text = tip.Length <= 127 ? tip : tip[..127]; // limit NotifyIcon.Text
    }

    private void OnPlaybackFailed(PlaybackFailure failure) =>
        ShowWarning(failure.Path is null
            ? $"Pro {Describe(failure.Type)} není nastavený zvuk – pípnuto."
            : $"Zvuk {failure.Path} nešel přehrát – pípnuto.\n{failure.Error?.Message}");

    internal static string Describe(BellType type) => type switch
    {
        BellType.Warning => "varování",
        BellType.PomodoroEnd => "konec pomodora",
        BellType.NewHalfHour => "nová půlhodina",
        _ => type.ToString(),
    };
}
