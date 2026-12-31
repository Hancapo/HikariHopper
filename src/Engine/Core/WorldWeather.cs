namespace HikariHopper.Core;

/// <summary>A weather a game's world can be shown in.</summary>
/// <param name="Id">Its name in the game's files: "EXTRASUNNY".</param>
/// <param name="Name">What it's called: "Extra Sunny".</param>
/// <param name="Icon">Its picture, one of the weathers' (WeatherIcon).</param>
internal sealed record WorldWeather(string Id, string Name, string Icon);
