using Lumina;

/// <summary>Reads a file from the installed game (FFXIV_SQPACK), or from disk when the path is a file that exists.</summary>
public static class GameFiles
{
    static GameData data;

    public static GameData Data => data ??= Open();

    static GameData Open()
    {
        var path = Environment.GetEnvironmentVariable("FFXIV_SQPACK");
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            throw new InvalidOperationException(
                @"Set FFXIV_SQPACK to the game's sqpack folder, e.g. C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack");
        return new GameData(path, new LuminaOptions { PanicOnSheetChecksumMismatch = false });
    }

    public static byte[] Read(string path)
    {
        if (File.Exists(path))
            return File.ReadAllBytes(path);
        return Data.GetFile(path)?.Data ?? throw new FileNotFoundException("Neither in the game nor on disk: " + path);
    }
}
