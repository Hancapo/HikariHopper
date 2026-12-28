using HikariHopper.Rendering;
using HikariHopper.Rendering.World;
using HikariHopper.Games.Rdr2.Rendering;

using CommonFury;

namespace HikariHopper.Games.Rdr2.World;

/// <summary>Red Dead Redemption 2's sky around its world, as its files set it, read as the streaming starts.</summary>
internal sealed class Rdr2WorldEnvironment(Func<Rdr2Sky?> read, Rdr2AmbientFiles? ground = null) : WorldEnvironment
{
    private readonly Task<Rdr2Sky?> sky = Task.Run(read);

    // The view doesn't wait for it: the world is drawn under the stand-in sky until it comes.
    public override bool Reading => false;

    public override Task Read => sky;

    public override bool Update(ViewportRenderer viewport, float hours)
    {
        // As soon as it's read, and again for a viewport that hasn't it.
        if (sky.IsCompletedSuccessfully && sky.Result is { } air && viewport.WorldPasses is not Rdr2WorldPasses)
            viewport.ShowWorldPasses(new Rdr2WorldPasses(viewport, air, ground));
        return false;
    }
}
