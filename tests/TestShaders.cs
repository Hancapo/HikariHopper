using HikariHopper.Rendering;

namespace HikariHopper.Tests;

internal static class TestShaders
{
    // Check the names in the manifests independently of the compiled packs.
    internal static IEnumerable<string> ModuleNames()
    {
        foreach (var assembly in ViewportRenderer.ShaderAssemblies)
        {
            string prefix = assembly == typeof(TestShaders).Assembly ? "HikariHopper.Tests" : "HikariHopper";
            using Stream? stream = assembly.GetManifestResourceStream(prefix + ".Shaders.modules.txt");
            if (stream is null)
                continue;

            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                string entry = line.Trim();
                if (entry.Length > 0 && !entry.StartsWith('#'))
                    yield return entry.Split('=', 2)[0].Trim();
            }
        }
    }

    internal static string Read(string name)
    {
        using Stream stream = typeof(TestShaders).Assembly.GetManifestResourceStream("HikariHopper.Tests.Shaders." + name)
            ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
