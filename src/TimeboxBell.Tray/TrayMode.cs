namespace TimeboxBell.Tray;

/// <summary>
/// Co program na liště dělá. Zvonění bez blokování spánku nedává smysl (uspaný počítač nezazvoní),
/// proto jsou jen tři režimy.
/// </summary>
internal enum TrayMode
{
    /// <summary>Zvoní a brání uspání počítače a zhasnutí obrazovky (výchozí po spuštění).</summary>
    RingAndKeepAwake,

    /// <summary>Nezvoní, jen brání uspání – pro další počítače, na kterých zvonit nemá.</summary>
    KeepAwakeOnly,

    /// <summary>Nezvoní a počítač se může uspat.</summary>
    Off,
}
