using TimeboxBell.Core;
using TimeboxBell.Tray;

namespace TimeboxBell.Windows.Tests;

public class TrayApplicationTests
{
    [Fact]
    public void Menu_ShowsNextBellModesAndExit()
    {
        using var app = Create(new DateTime(2026, 11, 20, 10, 5, 0), out _, out _);

        Assert.Equal("Další zvonění: 10:23 varování", app.NextBellItem.Text);
        Assert.False(app.NextBellItem.Enabled);
        Assert.Equal("Zvonit a nevypínat počítač", app.RingItem.Text);
        Assert.Equal("Jen nevypínat počítač (bez zvuku)", app.KeepAwakeOnlyItem.Text);
        Assert.StartsWith("Vypnuto", app.OffItem.Text);
        Assert.Equal("Ukončit", app.ExitItem.Text);
        Assert.Contains("Další zvonění: 10:23 varování", app.ToolTipText);
    }

    [Fact]
    public void Start_RingsAndKeepsAwake()
    {
        using var app = Create(new DateTime(2026, 11, 20, 10, 5, 0), out _, out _, out var keepAwake);

        app.Start();

        Assert.Equal(TrayMode.RingAndKeepAwake, app.Mode);
        AssertChecked(app, app.RingItem);
        Assert.True(app.IsKeepingAwake);
        Assert.Equal(1, keepAwake.Active);
        Assert.Contains("zvoní, PC se neuspí", app.ToolTipText);
    }

    [Fact]
    public void KeepAwakeOnly_SilencesBells_KeepsAwake_RingAgain_DoesNotReplayMissed()
    {
        using var app = Create(new DateTime(2026, 11, 20, 10, 22, 0), out var clock, out var output, out var keepAwake);
        app.Start();

        app.KeepAwakeOnlyItem.PerformClick();
        Assert.Equal(TrayMode.KeepAwakeOnly, app.Mode);
        AssertChecked(app, app.KeepAwakeOnlyItem);
        Assert.Equal(1, keepAwake.Active);
        Assert.Equal(1, keepAwake.Acquired); // blokování trvá, znovu se nezískává
        Assert.StartsWith("Bez zvuku", app.NextBellItem.Text);
        Assert.Contains("bez zvuku, PC se neuspí", app.ToolTipText);
        Run(app, clock, TimeSpan.FromMinutes(4)); // přes :23 a :25

        app.RingItem.PerformClick();
        AssertChecked(app, app.RingItem);
        Run(app, clock, TimeSpan.FromMinutes(5)); // 10:26–10:31

        Assert.Equal([BellSounds.Default.GetPath(BellType.NewHalfHour)!], output.Played);
    }

    [Fact]
    public void Off_SilencesBellsAndReleasesKeepAwake_RingAgain_AcquiresIt()
    {
        using var app = Create(new DateTime(2026, 11, 20, 10, 22, 0), out var clock, out var output, out var keepAwake);
        app.Start();

        app.OffItem.PerformClick();
        Assert.Equal(TrayMode.Off, app.Mode);
        AssertChecked(app, app.OffItem);
        Assert.False(app.IsKeepingAwake);
        Assert.Equal(0, keepAwake.Active);
        Assert.StartsWith("Vypnuto", app.NextBellItem.Text);
        Assert.Contains("vypnuto", app.ToolTipText);
        Run(app, clock, TimeSpan.FromMinutes(4));
        Assert.Empty(output.Played);

        app.RingItem.PerformClick();
        Assert.True(app.IsKeepingAwake);
        Assert.Equal(1, keepAwake.Active);
        Assert.Equal(2, keepAwake.Acquired);
    }

    [Fact]
    public void KeepAwakeRefused_ModeStays_ToolTipSaysPcMaySleep()
    {
        var keepAwake = new FakeKeepAwake { Refuse = true };
        using var app = new TrayApplication(
            TimeboxBellSettings.Default, new FixedClock(new DateTime(2026, 11, 20, 10, 5, 0)), new RecordingOutput(), keepAwake.Acquire);

        app.Start();

        Assert.Equal(TrayMode.RingAndKeepAwake, app.Mode);
        Assert.False(app.IsKeepingAwake);
        Assert.Contains("zvoní, PC se může uspat", app.ToolTipText);
    }

    [Fact]
    public void Exit_ReleasesKeepAwake()
    {
        using var app = Create(new DateTime(2026, 11, 20, 10, 0, 0), out _, out _, out var keepAwake);
        app.Start();

        app.ExitItem.PerformClick();

        Assert.Equal(0, keepAwake.Active);
    }

    [Fact]
    public void Tick_AfterBell_UpdatesNextBellText()
    {
        using var app = Create(new DateTime(2026, 11, 20, 10, 23, 0), out _, out var output);

        Assert.Equal(BellType.Warning, app.Tick());

        Assert.Equal("Další zvonění: 10:25 konec pomodora", app.NextBellItem.Text);
        Assert.Single(output.Played);
    }

    [Fact]
    public void Start_ShowsIconAndStartsTimer_Exit_StopsIt()
    {
        using var app = Create(new DateTime(2026, 11, 20, 10, 0, 0), out _, out _);
        Assert.False(app.IsRunning);

        app.Start();
        Assert.True(app.IsRunning);

        app.ExitItem.PerformClick();
        Assert.False(app.IsRunning);
    }

    [Fact]
    public void EmptySchedule_SaysSo()
    {
        var settings = TimeboxBellSettings.Default with { Schedule = new BellSchedule([]) };
        using var app = new TrayApplication(
            settings, new FixedClock(new DateTime(2026, 11, 20, 10, 0, 0)), new RecordingOutput(), new FakeKeepAwake().Acquire);

        Assert.Equal("Rozvrh je prázdný", app.NextBellItem.Text);
    }

    private static TrayApplication Create(DateTime local, out FixedClock clock, out RecordingOutput output) =>
        Create(local, out clock, out output, out _);

    private static TrayApplication Create(DateTime local, out FixedClock clock, out RecordingOutput output, out FakeKeepAwake keepAwake)
    {
        clock = new FixedClock(local);
        output = new RecordingOutput();
        keepAwake = new FakeKeepAwake();
        return new TrayApplication(TimeboxBellSettings.Default, clock, output, keepAwake.Acquire);
    }

    private static void AssertChecked(TrayApplication app, ToolStripMenuItem expected)
    {
        foreach (var item in new[] { app.RingItem, app.KeepAwakeOnlyItem, app.OffItem })
        {
            Assert.Equal(item == expected, item.Checked);
        }
    }

    private static void Run(TrayApplication app, FixedClock clock, TimeSpan duration)
    {
        for (var t = TimeSpan.Zero; t < duration; t += TimeSpan.FromSeconds(5))
        {
            app.Tick();
            clock.Advance(TimeSpan.FromSeconds(5));
        }
    }

    /// <summary>Hodiny v pásmu Europe/Prague, posouvané ručně.</summary>
    internal sealed class FixedClock(DateTime local) : TimeProvider
    {
        private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

        private DateTimeOffset _utc = new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone => Zone;

        public override DateTimeOffset GetUtcNow() => _utc;

        public void Advance(TimeSpan by) => _utc += by;
    }

    /// <summary>Počítá získaná a dosud neuvolněná blokování spánku.</summary>
    internal sealed class FakeKeepAwake
    {
        public bool Refuse { get; init; }

        public int Acquired { get; private set; }

        public int Active { get; private set; }

        public IDisposable Acquire()
        {
            if (Refuse)
            {
                throw new InvalidOperationException("Odmítnuto.");
            }

            Acquired++;
            Active++;
            return new Release(this);
        }

        private sealed class Release(FakeKeepAwake owner) : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (!_disposed)
                {
                    owner.Active--;
                    _disposed = true;
                }
            }
        }
    }

    internal sealed class RecordingOutput : ISoundOutput
    {
        public List<string> Played { get; } = [];

        public void Play(string path) => Played.Add(path);

        public void Beep()
        {
        }
    }
}
