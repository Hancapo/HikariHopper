using HikariHopper.Rendering.Animation;

namespace HikariHopper.ViewModels;

/// <summary>A dictionary of animation clips (.ycd) opened to be played on the objects it animates.</summary>
/// <param name="Contents">What it animates, as it's read.</param>
/// <param name="Open">Reads an object's model, with its animation: on any thread but where the dictionary's folder is read, the UI's.</param>
internal sealed record AnimationFile(string Name, Task<AnimationContents> Contents, Func<AnimatedObject, ModelFile> Open);
