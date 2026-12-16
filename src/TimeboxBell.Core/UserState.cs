namespace TimeboxBell.Core;

/// <summary>
/// Volby uživatele měněné za běhu (na rozdíl od appsettings.json). Ukládají se pro uživatele a jen na
/// tomto počítači, viz <see cref="UserStateStore"/>.
/// </summary>
public sealed record UserState
{
    /// <summary>Krok hlasitosti v procentech.</summary>
    public const int VolumeStep = 5;

    /// <summary>Nejvyšší hlasitost v procentech (= hlasitost podle mixéru Windows).</summary>
    public const int MaxVolume = 100;

    private readonly int _volume;

    /// <param name="volume">Hlasitost v procentech; zaokrouhlí se na <see cref="VolumeStep"/> a omezí na 0–100.</param>
    public UserState(int volume) => Volume = volume;

    /// <summary>Výchozí stav, když soubor chybí nebo je poškozený: plná hlasitost, tedy jako bez nastavení.</summary>
    public static UserState Default { get; } = new(MaxVolume);

    /// <summary>Hlasitost zvonění v procentech (0–100, po <see cref="VolumeStep"/>).</summary>
    public int Volume
    {
        get => _volume;
        init => _volume = NormalizeVolume(value);
    }

    /// <summary>Zaokrouhlí hlasitost na nejbližší násobek <see cref="VolumeStep"/> a omezí ji na 0–100.</summary>
    public static int NormalizeVolume(int volume) =>
        Math.Clamp((int)Math.Round(volume / (double)VolumeStep) * VolumeStep, 0, MaxVolume);
}
