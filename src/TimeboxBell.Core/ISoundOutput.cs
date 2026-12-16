namespace TimeboxBell.Core;

/// <summary>Zvukový výstup. Skutečná implementace je v TimeboxBell.Windows, v testech se nahrazuje falešnou.</summary>
public interface ISoundOutput
{
    /// <summary>
    /// Hlasitost v procentech (0–100) relativně k mixéru Windows, použije se před každým přehráním;
    /// <c>null</c> = hlasitost neměnit (řídí ji jen mixér Windows).
    /// </summary>
    int? Volume { get; set; }

    /// <summary>Spustí přehrávání .wav souboru. Pokud soubor chybí nebo nejde přehrát, vyhodí výjimku.</summary>
    void Play(string path);

    /// <summary>Záložní pípnutí, když zvuk nejde přehrát.</summary>
    void Beep();
}
