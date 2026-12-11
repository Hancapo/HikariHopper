using System.Reflection;

namespace HikariHopper.Tests;

/// <summary>What keeps the tests out of each other's way.</summary>
public sealed class TestIsolationTests
{
    [Fact]
    public void Every_class_on_the_explorers_test_environment_runs_alone_with_it()
    {
        // Its seams are process-wide (the clipboard, the settings key, the cache folder, the game keys): a class on it
        // outside the collection swaps them under every other class running alongside.
        string[] outside = [.. typeof(ExplorerTestBase).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(ExplorerTestBase))
                && type.GetCustomAttribute<CollectionAttribute>() is not { Name: ExplorerCollection.Name })
            .Select(type => type.Name)
            .Order()];
        Assert.Empty(outside);
    }
}
