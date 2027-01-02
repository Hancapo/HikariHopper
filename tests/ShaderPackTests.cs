using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using HikariHopper.Gpu;
using HikariHopper.Rendering;

namespace HikariHopper.Tests;

/// <summary>The compiled shaders as they're embedded (tools/ShaderCompiler): each there whole, no larger than it has to be.</summary>
public sealed class ShaderPackTests
{
    [Fact]
    public void Every_shader_is_a_whole_container_without_what_nothing_reads()
    {
        int shaders = 0;
        foreach (var (pack, open) in Packs())
        {
            var modules = new Dictionary<string, ShaderPack.PackedModule>();
            ShaderPack.Read(open, modules);
            Assert.NotEmpty(modules);
            foreach (var (name, module) in modules)
                foreach (var (entry, heap) in module.Entries.Keys)
                {
                    ReadOnlySpan<byte> code = module.Find(entry, heap)!.Value.Span;
                    string shader = $"{pack} {name} {entry}";
                    Assert.True(code[..4].SequenceEqual("DXBC"u8), shader);
                    Assert.True(BinaryPrimitives.ReadInt32LittleEndian(code[24..]) == code.Length, shader);
                    // The container's parts, by their four letters.
                    var parts = new List<string>();
                    for (int i = 0; i < BinaryPrimitives.ReadInt32LittleEndian(code[28..]); i++)
                        parts.Add(Encoding.ASCII.GetString(code.Slice(BinaryPrimitives.ReadInt32LittleEndian(code[(32 + 4 * i)..]), 4)));
                    Assert.True(parts.Contains("DXIL") && !parts.Contains("STAT") && !parts.Contains("ILDB"), $"{shader}: {string.Join(' ', parts)}");
                    shaders++;
                }
            Assert.Null(modules.Values.First().Find("vs_none", false));
        }
        Assert.True(shaders > 700, $"{shaders} shaders");
    }

    [Fact]
    public void Shaders_that_are_the_same_are_kept_once_and_unpacked_when_one_is_asked_for()
    {
        var (_, open) = Packs().First(pack => pack.Name.Contains("Gta5", StringComparison.Ordinal));
        int opened = 0;
        var modules = new Dictionary<string, ShaderPack.PackedModule>();
        ShaderPack.Read(() => { opened++; return open(); }, modules);
        Assert.Equal(1, opened);

        (System.Range Place, string Code)[] kept = [.. modules.Values.SelectMany(module => module.Entries.Select(each => (each.Value, Convert.ToHexString(module.Find(each.Key.Entry, each.Key.Heap)!.Value.Span))))];

        Assert.Equal(2, opened);
        Assert.Equal(kept.Select(each => each.Code).Distinct().Count(), kept.Select(each => each.Place).Distinct().Count());
        Assert.True(kept.Select(each => each.Place).Distinct().Count() < kept.Length);
    }

    private static IEnumerable<(string Name, Func<Stream> Open)> Packs() =>
        from Assembly assembly in ViewportRenderer.ShaderAssemblies
        from name in assembly.GetManifestResourceNames()
        where name.EndsWith(".Shaders.dxil.pack", StringComparison.Ordinal)
        select (name, (Func<Stream>)(() => assembly.GetManifestResourceStream(name)!));
}
