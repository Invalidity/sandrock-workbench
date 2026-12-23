using System;
using Pathea;
using Pathea.Audios;
using Pathea.UISystemV2.UI;
using UnityEngine;

namespace SandrockWorkbench;

// What stops while the menu is open. Decided anew every frame instead of when
// the menu opens and closes, so a load, a trip to the title screen or an error
// in the menu cannot leave the game paused.
internal static class Pause
{
    private static readonly Locker Clock = new Locker();
    private static readonly object Key = new object();
    private static bool clockHeld, gameHeld, soundHeld, muted;

    public static void Register()
    {
        try
        {
            new Patch(HarmonyLib.AccessTools.Method(typeof(UITextAutoShow), nameof(UITextAutoShow.Update)), prefix: nameof(HoldText), owner: typeof(Pause)).Set(true);
            new Patch(HarmonyLib.AccessTools.Method(typeof(uLipSyncWwiseBakePlayer), nameof(uLipSyncWwiseBakePlayer.ManualUpdate)), prefix: nameof(HoldLips), owner: typeof(Pause)).Set(true);
        }
        catch (Exception e)
        {
            Features.Broken.Add("Menu › Pause dialogue");
            Plugin.Log.LogError(e);
        }
    }

    public static void Update(bool menuOpen)
    {
        bool open = menuOpen && Game.InGame && !Game.Loading;
        bool holdClock = open && Plugin.Pause.Value != PauseMode.Nothing;
        if (holdClock != clockHeld)
        {
            if (holdClock) Game.Time.AddPauseLock(Clock); else Game.Time?.RemovePauseLock(Clock);
            clockHeld = holdClock;
        }
        bool holdGame = open && Plugin.Pause.Value == PauseMode.WholeGame;
        if (holdGame != gameHeld)
        {
            // What the game's own full-screen menus use. It counts its holders,
            // so cutscenes keep their own pause.
            var pause = UISystemMgr.Instance.UIPauseMgr;
            if (holdGame) pause.AddGamePause(Key); else pause.RemoveGamePause(Key);
            gameHeld = holdGame;
        }
        // A suspended engine still plays a 10 ms piece whenever something in the
        // world posts a sound, which outdoors is many times a second.
        if (holdGame != muted)
        {
            AkSoundEngine.SetOutputVolume(0, holdGame ? 0f : 1f);
            muted = holdGame;
        }
        // The game's pause leaves music and voices playing.
        if (holdGame != soundHeld)
        {
            if (holdGame) AkSoundEngine.Suspend(); else AkSoundEngine.WakeupFromSuspend();
            AkSoundEngine.RenderAudio();
            soundHeld = holdGame;
        }
    }

    // The game wakes the sound whenever its window gains or loses focus.
    public static void FocusChanged() => soundHeld = false;

    // Dialogue text and cutscene lips run on real time.
    private static bool HoldText() => !gameHeld;

    private static bool HoldLips(uLipSyncWwiseBakePlayer __instance)
    {
        if (gameHeld) __instance.startTime += Time.unscaledDeltaTime;
        return !gameHeld;
    }
}
