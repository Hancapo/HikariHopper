namespace HikariHopper.Games.WatchDogs;

/// <summary>
/// The Watch Dogs material types with a ported shader: each descriptor name, and the mapping that fills a
/// material of it for its &lt;type&gt;.wgsl.
/// </summary>
internal static class WatchDogsMaterialTypes
{
    public static readonly IReadOnlyDictionary<string, Action<WatchDogsMaterialReader>> Fills = new Dictionary<string, Action<WatchDogsMaterialReader>>(StringComparer.Ordinal)
    {
        ["DriverGeneric"] = DriverGeneric.Fill,
        ["DriverCloth"] = DriverCloth.Fill,
        ["Character"] = Character.Fill,
        ["DriverHair"] = DriverHair.Fill,
        ["DriverEye"] = DriverEye.Fill,
        ["DriverCarPaint"] = DriverCarPaint.Fill,
        ["DriverCarGeneric"] = DriverCarGeneric.Fill,
        ["DriverGlass"] = DriverGlass.Fill,
        ["VehicleLightHalo"] = VehicleLightHalo.Fill,
        ["DriverBuilding"] = DriverBuilding.Fill,
        ["Unlit"] = Unlit.Fill,
        ["WindowLight"] = WindowLight.Fill,
        ["NeonSign"] = NeonSign.Fill,
        ["DriverVegetation"] = DriverVegetation.Fill,
        ["RealTreeDriverTrunk"] = RealTreeDriverTrunk.Fill,
        ["RealTreeDriverLeaf"] = RealTreeDriverLeaf.Fill,
        ["DriverNexusmon"] = DriverNexusmon.Fill,
        ["DriverWater"] = DriverWater.Fill,
        ["WaterFlow"] = WaterFlow.Fill,
        ["DriverWaterDecal"] = DriverWaterDecal.Fill,
        ["DriverMinimap"] = DriverMinimap.Fill,
        ["DriverWire"] = DriverWire.Fill,
        ["Dots"] = Dots.Fill,
        ["AloneBarrier"] = AloneBarrier.Fill,
    };
}
