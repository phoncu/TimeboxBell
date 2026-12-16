namespace TimeboxBell.Core.Tests;

public sealed class UserStateStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("TimeboxBell.UserState.").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string StatePath => Path.Combine(_dir, "TimeboxBell", UserStateStore.FileName);

    [Fact]
    public void DefaultPath_IsInLocalAppData()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TimeboxBell", "user-state.json");

        Assert.Equal(expected, UserStateStore.DefaultPath);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefault_WithoutWarning()
    {
        var result = new UserStateStore(StatePath).Load();

        Assert.Equal(UserState.Default, result.State);
        Assert.Equal(100, result.State.Volume);
        Assert.Null(result.Warning);
    }

    [Fact]
    public void Save_ThenLoad_RestoresVolume_AndCreatesFolder()
    {
        var store = new UserStateStore(StatePath);

        store.Save(new UserState(65));

        Assert.True(File.Exists(StatePath));
        Assert.Equal(new UserState(65), store.Load().State);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(StatePath)!, "*.tmp"));
    }

    [Fact]
    public void Save_OverwritesExistingFile()
    {
        var store = new UserStateStore(StatePath);
        store.Save(new UserState(30));

        store.Save(new UserState(80));

        Assert.Equal(80, store.Load().State.Volume);
    }

    [Theory]
    [InlineData("tohle není JSON")]
    [InlineData("{ \"Volume\": \"hlasitě\" }")]
    [InlineData("[1, 2]")]
    public void Load_CorruptFile_ReturnsDefault_WithWarning(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        File.WriteAllText(StatePath, content);

        var result = new UserStateStore(StatePath).Load();

        Assert.Equal(UserState.Default, result.State);
        Assert.NotNull(result.Warning);
        Assert.Contains(StatePath, result.Warning);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("{ \"Volume\": 40, \"NeznamyKlic\": 1 }")]
    public void Load_EmptyOrPartialFile_IsTolerated(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        File.WriteAllText(StatePath, content);

        var result = new UserStateStore(StatePath).Load();

        Assert.Null(result.Warning);
        Assert.Equal(content.Contains("40") ? 40 : 100, result.State.Volume);
    }

    [Fact]
    public void Load_OutOfRangeVolume_IsNormalized()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        File.WriteAllText(StatePath, "{ \"Volume\": 250 }");

        Assert.Equal(100, new UserStateStore(StatePath).Load().State.Volume);
    }

    [Fact]
    public void Save_Failure_Throws_IOException_OrUnauthorized()
    {
        // Složka místo souboru – zápis musí selhat výjimkou, kterou volající zachytí.
        Directory.CreateDirectory(StatePath);

        var ex = Record.Exception(() => new UserStateStore(StatePath).Save(new UserState(50)));

        Assert.True(ex is IOException or UnauthorizedAccessException, ex?.GetType().FullName);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(5, 5)]
    [InlineData(62, 60)]
    [InlineData(63, 65)]
    [InlineData(97, 95)]
    [InlineData(98, 100)]
    [InlineData(-10, 0)]
    [InlineData(150, 100)]
    public void NormalizeVolume_RoundsToStepAndClamps(int input, int expected)
    {
        Assert.Equal(expected, UserState.NormalizeVolume(input));
        Assert.Equal(expected, new UserState(input).Volume);
    }
}
