using System.Text.Json;

namespace TimeboxBell.Core;

/// <summary>Výsledek načtení stavu.</summary>
/// <param name="State">Načtený stav, nebo výchozí, když soubor chybí nebo je poškozený.</param>
/// <param name="Warning">Zpráva pro uživatele, když soubor nešel přečíst; jinak <c>null</c>.</param>
public sealed record UserStateLoadResult(UserState State, string? Warning);

/// <summary>
/// Ukládá <see cref="UserState"/> do JSON souboru, výchozí je <c>%LOCALAPPDATA%\TimeboxBell\user-state.json</c>
/// (Local, ne Roaming – volby patří tomuto počítači). Smazáním souboru se volby vrátí na výchozí.
/// </summary>
/// <remarks>
/// Na rozdíl od appsettings.json je načítání shovívavé: poškozený soubor nezastaví program, jen se použije
/// výchozí stav a vrátí varování. Neznámé klíče se ignorují (soubor zapisuje program, ne uživatel).
/// </remarks>
public sealed class UserStateStore
{
    /// <summary>Název souboru stavu.</summary>
    public const string FileName = "user-state.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public UserStateStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    /// <summary><c>%LOCALAPPDATA%\TimeboxBell\user-state.json</c>.</summary>
    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TimeboxBell", FileName);

    /// <summary>Plná cesta k souboru stavu.</summary>
    public string Path { get; }

    /// <summary>Načte stav; chybějící soubor znamená výchozí stav bez varování. Nevyhazuje výjimky.</summary>
    public UserStateLoadResult Load()
    {
        if (!File.Exists(Path))
        {
            return new UserStateLoadResult(UserState.Default, null);
        }

        try
        {
            var json = File.ReadAllText(Path);
            var dto = string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<UserStateDto>(json, Options);
            return new UserStateLoadResult(dto?.Volume is { } volume ? new UserState(volume) : UserState.Default, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new UserStateLoadResult(
                UserState.Default,
                $"Uložené volby {Path} nejde přečíst, použije se výchozí hlasitost. {ex.Message}");
        }
    }

    /// <summary>
    /// Uloží stav. Zapisuje se do dočasného souboru, který pak nahradí původní, takže pád uprostřed
    /// zápisu soubor nepoškodí. Složka se v případě potřeby vytvoří.
    /// </summary>
    /// <exception cref="IOException">Soubor nejde zapsat.</exception>
    /// <exception cref="UnauthorizedAccessException">Chybí oprávnění k zápisu.</exception>
    public void Save(UserState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);

        var temp = Path + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new UserStateDto { Volume = state.Volume }, Options));
            File.Move(temp, Path, overwrite: true);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Zbytek dočasného souboru nevadí, příští uložení ho přepíše.
        }
    }

    private sealed class UserStateDto
    {
        public int? Volume { get; set; }
    }
}
