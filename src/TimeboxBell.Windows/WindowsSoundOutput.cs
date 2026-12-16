using System.Media;
using System.Runtime.InteropServices;
using TimeboxBell.Core;

namespace TimeboxBell.Windows;

/// <summary>
/// Přehrává .wav přes <see cref="SoundPlayer"/> (winmm PlaySound). Zvuk jde do výchozího výstupního
/// zařízení (např. sluchátek) s hlasitostí podle mixéru Windows.
/// </summary>
/// <remarks>
/// <see cref="Volume"/> se nastavuje přes <c>waveOutSetVolume</c>, což od Windows Vista mění hlasitost
/// relace tohoto programu (jeho posuvník v mixéru Windows). Nad hlasitost Windows zesílit neumí.
/// </remarks>
public sealed class WindowsSoundOutput : ISoundOutput
{
    private const int BeepFrequencyHz = 880;
    private const int BeepDurationMs = 300;

    private readonly object _gate = new();
    private SoundPlayer? _current;

    /// <inheritdoc />
    /// <remarks>
    /// Nastavuje se před každým přehráním, takže vyhraje i nad změnou posuvníku programu v mixéru Windows.
    /// </remarks>
    public int? Volume { get; set; }

    /// <inheritdoc />
    /// <remarks>
    /// Soubor se načte a ověří synchronně (chybějící soubor → <see cref="FileNotFoundException"/>,
    /// poškozený soubor → výjimka ze <see cref="SoundPlayer"/>), přehrávání pak běží na pozadí.
    /// Nové zvonění přeruší předchozí, pokud ještě hraje.
    /// </remarks>
    public void Play(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Zvukový soubor neexistuje: {path}", path);
        }

        var player = new SoundPlayer(path);
        try
        {
            player.Load();
            ApplyVolume();
            player.Play();
        }
        catch
        {
            player.Dispose();
            throw;
        }

        lock (_gate)
        {
            // Instance má žít, dokud zvuk hraje; drží se do dalšího zvonění.
            var previous = _current;
            _current = player;
            previous?.Dispose();
        }
    }

    /// <summary>Zastaví právě hrající zvuk (používají testy, aby nerušily okolí).</summary>
    internal void Stop()
    {
        lock (_gate)
        {
            _current?.Stop();
        }
    }

    /// <inheritdoc />
    public void Beep() => Console.Beep(BeepFrequencyHz, BeepDurationMs);

    /// <summary>Aktuální hlasitost relace programu v procentech (pro testy), nebo <c>null</c> při chybě.</summary>
    internal static int? ReadVolume() =>
        waveOutGetVolume(IntPtr.Zero, out var volume) == MmSysErrNoError
            ? (int)Math.Round((volume & 0xFFFF) * 100.0 / 0xFFFF)
            : null;

    private void ApplyVolume()
    {
        if (Volume is not { } percent)
        {
            return;
        }

        // Levý kanál v dolním, pravý v horním slově, 0–0xFFFF. Chyba se ignoruje: zvuk raději zazní
        // hlasitostí podle mixéru, než aby se kvůli hlasitosti jen pípalo.
        var level = (uint)Math.Round(Math.Clamp(percent, 0, 100) * 0xFFFF / 100.0);
        _ = waveOutSetVolume(IntPtr.Zero, level | (level << 16));
    }

    private const uint MmSysErrNoError = 0;

    [DllImport("winmm.dll")]
    private static extern uint waveOutSetVolume(IntPtr hwo, uint dwVolume);

    [DllImport("winmm.dll")]
    private static extern uint waveOutGetVolume(IntPtr hwo, out uint pdwVolume);
}
