using System;
using System.Collections.Generic;
using HarmonyLib;
using Pathea;
using Pathea.FrameworkNs;
using Pathea.HomeNs;
using Pathea.SleepNs;
using Pathea.TimeNs;
using Pathea.WeatherNs;
using Pathea.Wind;

namespace SandrockWorkbench;

// The pace of the clock, staying awake through the night, and the weather.
internal static class TimeFeatures
{
    private const string S = "World";
    private static readonly Type Own = typeof(TimeFeatures);

    public static IEnumerable<Feature> Pace()
    {
        var f = Features.Slider(S, "Time", "clock", "Clock speed", "On top of the game's own setting. Machines and crops follow the clock", 0.1f, 1f, 0.1f, "×");
        f.OnSlide = v => { if (Game.Time?.TimeSetting != null) Game.Time.TimeScale = Game.Time.TimeSetting.defaultTimeScale * v; };
        // Loading a save puts the game's own pace back.
        f.Tick = () => f.OnSlide(f.Value);
        yield return f;
    }

    public static IEnumerable<Feature> StayUp()
    {
        // Always on: once someone is awake at 7, the day has to start even if
        // the switch was turned off during the night or the save was reloaded.
        new Patch(AccessTools.Method(typeof(SleepModule), nameof(SleepModule.OnAfterHourChange)), postfix: nameof(BeginDayAwake), owner: Own).Set(true);
        var night = new Patch(AccessTools.Method(typeof(SleepModule), nameof(SleepModule.OnEndSleepTime)), prefix: nameof(StayAwake), owner: Own);
        var f = Features.Toggle(S, "Time", "stayup", "Stay up past 3 AM", "The new day starts at 7 AM without rest or an autosave, or when you go to bed");
        f.OnToggle = night.Set;
        yield return f;
    }

    private static bool StayAwake() => false;

    // The game has a switch of its own for this, but it starts the new day at
    // 3 AM. The date only turns at 7, so the weather would stay a day behind and
    // going to bed after 3 would start the same day twice.
    private static void BeginDayAwake(SleepModule __instance, int hour)
    {
        var time = Game.Time;
        if (__instance.isSleeping && !__instance.isRest || time.CurrentTime.Hour < time.EndSleepHour) return;
        if (!time.IsInSleepHour((time.CurrentTime - new GameTimeSpan(hour, 0, 0)).Hour)) return;
        ((Action)AccessTools.Field(typeof(SleepModule), "BeforePlayerWakeUpEvent").GetValue(__instance))?.Invoke();
        __instance.OnEndSleep();
    }

    private static readonly string[] Names = { "Sunny", "Rain", "Sandstorm", "Cloudy", "Hot", "Snow" };

    public static IEnumerable<Feature> Sky()
    {
        yield return Features.Choice(S, "Weather", "weather", "Weather today", "Until the next morning. Days with weather set by the game keep it", Names,
            () => (int)Module<WeatherModule>.Self.CurWeather, i => SetToday((Weather)i));

        var plain = new Patch(AccessTools.Method(typeof(WeatherModule), nameof(WeatherModule.GetForecastInternal)), postfix: nameof(AlwaysSunny), owner: Own);
        var f = Features.Toggle(S, "Weather", "norandom", "No random weather", "Coming days are sunny, except the ones the game or the story sets");
        f.OnToggle = plain.Set;
        yield return f;
    }

    private static void AlwaysSunny(ref Weather __result) => __result = Weather.Sunshine;

    // Goes through the list the game's story scripts use to set a day's weather,
    // which the save keeps.
    public static string SetToday(Weather weather)
    {
        var module = Module<WeatherModule>.Self;
        var date = Game.Time.CurrentLogicDate;
        if (module.GetFixedWeather(date) != Weather.Max) return "The game sets today's weather itself, so it stays as it is.";
        module.SetHistoryWeather(new GameDateTime(date.Year, date.Month, date.Day), weather);
        module.isWeatherDirty = false;
        module.SetWeather(weather);
        Module<WindModule>.Self.TriggerWeatherChange();
        Module<SandWallModule>.Self.OnWeatherChanged();
        Module<Pathea.EnvironmentNs.Environment>.Self.Trigger(Game.Time.CurrentTime.Season, weather, Game.Scene);
        return "Weather today: " + Names[(int)weather] + ".";
    }
}
