using TimeboxBell.Core;
using Timer = System.Windows.Forms.Timer;

namespace TimeboxBell.Tray;

/// <summary>Ikona v oznamovací oblasti s menu: další zvonění, volba režimu, hlasitost, ukončení.</summary>
internal sealed class TrayApplication : ApplicationContext
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(5);

    /// <summary>Jak dlouho po poslední změně hlasitosti se čeká na uložení a ukázku (aby tažení nespustilo lavinu zvuků).</summary>
    private static readonly TimeSpan VolumeCommitDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>Ukázka při změně hlasitosti – zvuk, který zní nejčastěji.</summary>
    private const BellType PreviewBell = BellType.PomodoroEnd;

    private readonly BellSchedule _schedule;
    private readonly TimeProvider _timeProvider;
    private readonly ISoundOutput _output;
    private readonly BellPlayer _player;
    private readonly BellRunner _runner;
    private readonly UserStateStore _userState;
    private readonly Func<IDisposable> _acquireKeepAwake;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Timer _timer;
    private readonly Timer _volumeTimer;
    private readonly Dictionary<TrayMode, Icon> _icons =
        Enum.GetValues<TrayMode>().ToDictionary(mode => mode, TrayIcons.Create);

    private IDisposable? _keepAwake;
    private string? _startupWarning;

    /// <param name="acquireKeepAwake">
    /// Začne bránit uspání (výsledek se uvolní přes Dispose); při odmítnutí vyhodí <see cref="InvalidOperationException"/>.
    /// Volá se i uvolňuje ve vlákně UI.
    /// </param>
    /// <param name="userState">Úložiště hlasitosti; načte se hned, chyba se ohlásí v <see cref="Start"/>.</param>
    public TrayApplication(
        TimeboxBellSettings settings,
        TimeProvider timeProvider,
        ISoundOutput output,
        Func<IDisposable> acquireKeepAwake,
        UserStateStore userState)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _schedule = settings.Schedule;
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _acquireKeepAwake = acquireKeepAwake ?? throw new ArgumentNullException(nameof(acquireKeepAwake));
        _userState = userState ?? throw new ArgumentNullException(nameof(userState));

        _player = new BellPlayer(settings.Sounds, output);
        _player.PlaybackFailed += OnPlaybackFailed;
        _runner = new BellRunner(new BellScheduler(_schedule, timeProvider), _player);

        var (state, warning) = _userState.Load();
        _startupWarning = warning;

        NextBellItem = new ToolStripMenuItem { Enabled = false };
        RingItem = new ToolStripMenuItem("Zvonit a nevypínat počítač", null, (_, _) => SetMode(TrayMode.RingAndKeepAwake));
        KeepAwakeOnlyItem = new ToolStripMenuItem("Jen nevypínat počítač (bez zvuku)", null, (_, _) => SetMode(TrayMode.KeepAwakeOnly));
        OffItem = new ToolStripMenuItem("Vypnuto (nezvonit, počítač se může uspat)", null, (_, _) => SetMode(TrayMode.Off));
        ExitItem = new ToolStripMenuItem("Ukončit", null, (_, _) => ExitThread());

        // Posuvník pracuje v krocích (0–20), takže hlasitost je vždy násobkem 5 %.
        VolumeLabel = new ToolStripLabel();
        VolumeSlider = new TrackBar
        {
            Minimum = 0,
            Maximum = UserState.MaxVolume / UserState.VolumeStep,
            SmallChange = 1,
            LargeChange = 2,
            TickFrequency = 2,
            TickStyle = TickStyle.BottomRight,
            AutoSize = false,
            Size = new Size(200, 32),
            Value = state.Volume / UserState.VolumeStep,
        };
        VolumeSlider.ValueChanged += (_, _) => OnVolumeChanged();
        var volumeHost = new ToolStripControlHost(VolumeSlider) { AutoSize = false, Size = VolumeSlider.Size };

        _menu = new ContextMenuStrip();
        _menu.Items.AddRange(
        [
            NextBellItem, new ToolStripSeparator(),
            RingItem, KeepAwakeOnlyItem, OffItem, new ToolStripSeparator(),
            VolumeLabel, volumeHost, new ToolStripSeparator(),
            ExitItem,
        ]);
        VolumeSlider.BackColor = _menu.BackColor;
        _menu.Opening += (_, _) => UpdateTexts();

        _notifyIcon = new NotifyIcon { ContextMenuStrip = _menu, Icon = _icons[Mode] };

        _timer = new Timer { Interval = (int)CheckInterval.TotalMilliseconds };
        _timer.Tick += (_, _) => Tick();

        _volumeTimer = new Timer { Interval = (int)VolumeCommitDelay.TotalMilliseconds };
        _volumeTimer.Tick += (_, _) => CommitVolume();

        _output.Volume = Volume;
        UpdateTexts();
    }

    internal ToolStripMenuItem NextBellItem { get; }

    internal ToolStripMenuItem RingItem { get; }

    internal ToolStripMenuItem KeepAwakeOnlyItem { get; }

    internal ToolStripMenuItem OffItem { get; }

    internal ToolStripMenuItem ExitItem { get; }

    internal ToolStripLabel VolumeLabel { get; }

    internal TrackBar VolumeSlider { get; }

    /// <summary>Hlasitost zvonění v procentech podle posuvníku.</summary>
    internal int Volume => VolumeSlider.Value * UserState.VolumeStep;

    /// <summary>Poslední varování zobrazené v bublině (pro testy).</summary>
    internal string? LastWarning { get; private set; }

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

        if (_startupWarning is not null)
        {
            ShowWarning(_startupWarning);
            _startupWarning = null;
        }
    }

    /// <summary>Jedna kontrola rozvrhu (volá ji časovač; testy přímo).</summary>
    internal BellType? Tick()
    {
        var bell = _runner.Tick();
        UpdateTexts();
        return bell;
    }

    internal void ShowWarning(string message)
    {
        LastWarning = message;
        _notifyIcon.ShowBalloonTip(10_000, "TimeboxBell", message, ToolTipIcon.Warning);
    }

    /// <summary>
    /// Dokončí změnu hlasitosti: uloží ji a přehraje ukázku (i v režimu bez zvuku – hlasitost se mění
    /// záměrně). Volá ji časovač po chvíli klidu; bez čekající změny nic nedělá.
    /// </summary>
    internal void CommitVolume()
    {
        if (!_volumeTimer.Enabled)
        {
            return;
        }

        _volumeTimer.Stop();
        SaveVolume();
        _player.Play(PreviewBell);
    }

    protected override void ExitThreadCore()
    {
        _timer.Stop();
        if (_volumeTimer.Enabled)
        {
            // Změna těsně před ukončením se uloží, ukázka už nemá smysl.
            _volumeTimer.Stop();
            SaveVolume();
        }

        _notifyIcon.Visible = false;
        ReleaseKeepAwake();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _volumeTimer.Dispose();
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

    /// <summary>Hlasitost platí hned (i pro zvonění během čekání), uložení a ukázka počkají na klid.</summary>
    private void OnVolumeChanged()
    {
        _output.Volume = Volume;
        UpdateVolumeText();
        _volumeTimer.Stop();
        _volumeTimer.Start();
    }

    private void SaveVolume()
    {
        try
        {
            _userState.Save(new UserState(Volume));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning($"Hlasitost nešla uložit do {_userState.Path}, po restartu bude původní.\n{ex.Message}");
        }
    }

    private void UpdateVolumeText() => VolumeLabel.Text = $"Hlasitost: {Volume} %";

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
        UpdateVolumeText();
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
