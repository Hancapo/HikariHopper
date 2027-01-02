using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

// Each manifest line names a module and lists its HLSL files in declaration order.
// Entry points use vs_, fs_ and cs_ for vertex, pixel and compute shaders respectively.
if (args is not [string manifest, string fileList, string bindings, string dxc, string cache, string pack])
    throw new ArgumentException("Expected manifest, file list, bindings, DXC, cache directory and output pack.");

Directory.CreateDirectory(cache);
var files = File.ReadLines(fileList).Select(line => line.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1]);
var modules = new Dictionary<string, List<Job>>();
string header = File.ReadAllText(bindings);
string version = $"{typeof(Job).Module.ModuleVersionId}:{FileVersionInfo.GetVersionInfo(dxc).FileVersion}";
foreach (string line in File.ReadLines(manifest).Select(line => line.Trim()))
{
    if (line.Length == 0 || line.StartsWith('#'))
        continue;

    if (line.Split('=', 2, StringSplitOptions.TrimEntries) is not [string name, string list] || name.Length == 0)
        throw new InvalidDataException($"Invalid shader module in {manifest}: {line}");
    string[] parts = list.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    var source = new StringBuilder(header).AppendLine();
    foreach (string part in parts)
        source.AppendLine($"#line 1 \"{part}\"").AppendLine(File.ReadAllText(files[part]));

    string text = source.ToString();
    string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(version + text)));
    string path = Path.Combine(cache, key + ".hlsl");
    File.WriteAllText(path, text);

    var jobs = new List<Job>();
    modules.Add(name, jobs);
    foreach (Match match in Regex.Matches(text, @"(?m)^[ \t]*\w+[ \t]+((?:vs|fs|cs)_\w+)\s*\([^;{}]*\)\s*(?::\s*\w+\s*)?\{"))
    {
        string entry = match.Groups[1].Value;
        jobs.Add(new(path, entry, false));
        if (parts.Contains("World/world_instances.hlsl") && !entry.StartsWith("cs_", StringComparison.Ordinal))
            jobs.Add(new(path, entry, true));
    }
    if (jobs.Count == 0)
        throw new InvalidDataException($"Shader module {name} has no entry points.");
}

var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 12) };
int failed = 0;
Parallel.ForEach(modules.Values.SelectMany(jobs => jobs).Distinct(), options, job =>
{
    if (File.Exists(job.Output))
        return;

    string temp = job.Output + $".{Environment.ProcessId}.tmp";
    // Without what describes the shader to who would ask (its reflection): nothing does.
    var start = new ProcessStartInfo(dxc)
    {
        UseShellExecute = false,
        ArgumentList = { "-nologo", "-Ges", "-Qstrip_reflect", "-WX", "-HV", "2021", "-T", job.Profile, "-E", job.Entry, "-Fo", temp, job.Source }
    };
    if (job.Heap)
        start.ArgumentList.Add("-DHH_INDIRECT=1");
    using var process = Process.Start(start)!;
    process.WaitForExit();
    if (process.ExitCode != 0)
    {
        Console.Error.WriteLine($"DXC failed for {job.Entry} ({(job.Heap ? "indirect" : "direct")}) in {job.Source}");
        Interlocked.Increment(ref failed);
        return;
    }
    File.Move(temp, job.Output, overwrite: true);
});
if (failed != 0)
    return 1;

// See ShaderPack.Read. Only publish the pack once every entry has compiled. First what it has and where its code is, then
// all the code, compressed as one, as the shaders are much alike; and the same code once, as modules share entry points.
using (var writer = new BinaryWriter(File.Create(pack + ".tmp")))
{
    var code = new MemoryStream();
    var placed = new Dictionary<string, int>();
    writer.Write("HHDX"u8);
    writer.Write(4);
    writer.Write(modules.Count);
    foreach ((string name, List<Job> jobs) in modules)
    {
        writer.Write(name);
        writer.Write(jobs.Count);
        foreach (Job job in jobs)
        {
            writer.Write(job.Entry);
            writer.Write(job.Heap);
            byte[] compiled = File.ReadAllBytes(job.Output);
            string hash = Convert.ToHexString(SHA256.HashData(compiled));
            if (!placed.TryGetValue(hash, out int at))
            {
                placed.Add(hash, at = (int)code.Length);
                code.Write(compiled);
            }
            writer.Write(at);
            writer.Write(compiled.Length);
        }
    }
    writer.Write((int)code.Length);
    writer.Flush();
    using var brotli = new BrotliStream(writer.BaseStream, CompressionLevel.SmallestSize, leaveOpen: true);
    code.WriteTo(brotli);
}
File.Move(pack + ".tmp", pack, overwrite: true);
return 0;

internal sealed record Job(string Source, string Entry, bool Heap)
{
    internal string Profile => Entry[0] switch { 'v' => "vs_6_0", 'f' => "ps_6_0", _ => "cs_6_0" };
    internal string Output => $"{Source}.{Entry}{(Heap ? ".indirect" : "")}.dxil";
}
