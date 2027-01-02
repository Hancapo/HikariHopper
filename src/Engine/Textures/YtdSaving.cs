namespace HikariHopper.Textures;

/// <summary>Reads and writes standalone texture dictionaries for the editor, each in its game's format.</summary>
public static class YtdSaving
{
    /// <summary>Reads a dictionary of any game's (<see cref="TextureDictionaryFormat.Of"/>).</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static TextureSet Read(ReadOnlySpan<byte> data) => TextureDictionaryFormat.Of(data).Read(data);

    /// <summary>Builds and verifies a dictionary's bytes, in its game's format, before any destination is touched.</summary>
    public static byte[] Serialize(TextureSet dictionary) => dictionary.Source.Write(dictionary);

    /// <summary>A dictionary's bytes as it's now, to be shown and not kept (<see cref="TextureDictionaryFormat.WriteQuickly"/>).</summary>
    public static byte[] SerializeQuickly(TextureSet dictionary) => dictionary.Source.WriteQuickly(dictionary);
}
