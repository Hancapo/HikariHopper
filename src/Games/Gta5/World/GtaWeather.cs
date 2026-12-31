using HikariHopper.Games.Gta5.Files;
using HikariHopper.Games.Gta5.Rendering;
using HikariHopper.Rendering;

namespace HikariHopper.Games.Gta5.World;

/// <summary>What a weather gives GTA V's world: its light, its clouds (none, where it lists no hat) and its wind and water.</summary>
internal sealed record GtaWeather(TimecycleWeather? Light, GtaCloudHats? Hats, GameWeatherWater? Water);
