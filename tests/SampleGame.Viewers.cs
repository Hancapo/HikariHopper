using System.Numerics;
using CommonFury;
using CommonFury.Numerics;
using HikariHopper.Rendering;
using HikariHopper.Textures;

namespace HikariHopper.Tests;

// Empty model and dictionary fixtures. Names choose the viewer, signatures choose the reader.
internal sealed partial class SampleGame
{
    internal override ModelFormat Models { get; } = new Shapes();
    public override TextureDictionaryFormat TextureDictionaries { get; } = new Swatches();

    private sealed class Shapes : ModelFormat
    {
        public override uint Magic => 0x50414853; // SHAP
        public override string? Kind(string name) => name.EndsWith(".shape", StringComparison.OrdinalIgnoreCase) ? "Shape" : null;
        public override IReadOnlyList<string> DictionaryNames(string name) => [Path.ChangeExtension(name, ".swatch")];
        public override ModelContent Read(string name, ReadOnlySpan<byte> data, ModelReadInputs inputs) =>
            data.SequenceEqual("SHAP"u8) ? new(Aabb3.Empty, new ViewportMesh(Vector3.Zero)) : throw new InvalidDataException();
        public override bool TakesTexturesBack => false;
        public override IReadOnlyList<DictionaryTexture> EmbeddedTextures(string name, ReadOnlySpan<byte> data) => [];
        public override byte[] EmbeddedDictionary(string name, ReadOnlySpan<byte> data, IReadOnlyList<DictionaryTexture>? given) =>
            throw new NotSupportedException();
    }

    private sealed class Swatches : TextureDictionaryFormat
    {
        public override string Extension => ".swatch";
        public override uint Magic => 0x54415753; // SWAT
        public override TextureSet Read(ReadOnlySpan<byte> data) =>
            data.SequenceEqual("SWAT"u8) ? new([], new Source(this)) : throw new InvalidDataException();
        internal override IReadOnlyList<DictionaryTexture> ViewerTextures(byte[] data) => Read(data).Textures;
    }

    private sealed record Source(Swatches Reader) : TextureDictionarySource
    {
        public override TextureDictionaryFormat Format => Reader;
        public override int MaximumDimension => 1;
        public override ValidationReport Validate(IEnumerable<DictionaryTexture> textures) => new([]);
        public override byte[] Write(TextureSet dictionary) => throw new NotSupportedException();
    }
}
