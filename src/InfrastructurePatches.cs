using HarmonyLib;
using Peak;
using Peak.Network;
using UnityEngine;
using Zorro.UI.Modal;

namespace dda;

[HarmonyPatch(typeof(AirportCheckInKiosk), "LoadIslandMaster")]
internal static class ContinuedDeparture
{
    private static bool Prefix(ref int ascent, ref byte[] serializedRunSettings) =>
        RunCoordinator.PrepareDeparture(ref ascent, ref serializedRunSettings);
}

[HarmonyPatch(typeof(AirportCheckInKiosk), "BeginIslandLoadRPC")]
internal static class ContinuedArrival
{
    private static void Prefix(int ascent) => RunCoordinator.ReceiveDeparture(ascent);
}

[HarmonyPatch(typeof(AchievementManager), "TryCompleteAscent")]
internal static class IndependentAscentProgress
{
    private static bool Prefix() => !Rules.Snapshot.IsExtended;
}

[HarmonyPatch(typeof(AscentUI), "Start")]
internal static class ContinuedHud
{
    private static AscentUI current;
    private static string officialText;
    private static void Postfix(AscentUI __instance)
    {
        current = __instance;
        officialText = __instance.text == null ? "" : __instance.text.text;
        Refresh();
    }
    internal static void Refresh()
    {
        if (current != null && current.text != null)
            current.text.text = Rules.Snapshot.IsExtended ? "续作天阶 " + Rules.Level : officialText;
    }
    internal static void Clear() { current = null; officialText = null; }
}

[HarmonyPatch(typeof(Quicksave), "SaveNow")]
internal static class ContinuedQuicksave
{
    private static void Postfix()
    {
        try { RunSaveStore.SaveCheckpoint(); }
        catch (System.Exception error) { Plugin.Log.LogError("Native save succeeded but Continued metadata did not save: " + error); }
    }
}

[HarmonyPatch(typeof(MainMenuMainPage), "ContinueFromQuicksaveClicked")]
internal static class ContinuedResumeClick
{
    private static bool Prefix()
    {
        // A second click while entering a room is ignored by PEAK. Do not disturb
        // that operation or start a run while validating the menu's cached save.
        if (NetworkingUtilities.EnteringRoom) return false;
        var run = Quicksave.SavedRun;
        if (RunSaveStore.CanResume(run.runId, run.ascent)) return true;
        ContinuedResume.Cancel();
        return false;
    }
}

[HarmonyPatch(typeof(Quicksave), "LoadSavedGameScene")]
internal static class ContinuedResume
{
    private static bool Prefix()
    {
        if (RunSaveStore.PrepareResume(Quicksave.SavedRunId, Quicksave.SavedRun.ascent)) return true;
        Cancel();
        return false;
    }

    internal static void Cancel()
    {
        bool pendingHost = Quicksave.ShouldUseSaveData && NetworkingUtilities.EnteringRoom;
        Quicksave.ShouldUseSaveData = false;
        NetworkingUtilities.EnteringRoom = false;
        // OnLobbyCreated sets HostState immediately before loading. PEAK's default
        // state leaves the pending Steam lobby. Never disconnect an active room.
        try
        {
            if (pendingHost && !Photon.Pun.PhotonNetwork.InRoom && GameHandler.Instance != null &&
                NetworkConnector.CurrentConnectionState is HostState)
                NetworkConnector.ChangeConnectionState<DefaultConnectionState>();
        }
        catch (System.Exception error) { Plugin.Log.LogWarning("Could not leave pending resume lobby: " + error.Message); }
        try
        {
            Modal.OpenModal(new DefaultHeaderModalOption("13DDA Continued", RunCoordinator.Notice),
                new ModalButtonsOption(new[] { new ModalButtonsOption.Option("OK", null) }));
        }
        catch (System.Exception error) { Plugin.Log.LogWarning("Could not display resume notice: " + error.Message); }
    }
}

[HarmonyPatch(typeof(Character), "ReviveCharacter")]
internal static class ContinuedRevivalPenalty
{
    private static void Prefix(Character __instance, out bool __state)
    {
        TornadoRecovery.Forget(__instance);
        __state = Rules.Enabled(12) && Rules.Owns(__instance) &&
            (__instance.data.dead || __instance.data.passedOut || __instance.data.fullyPassedOut);
    }
    private static void Postfix(Character __instance, bool applyStatus, bool __state)
    {
        if (!__state || !Rules.Snapshot.NerfedRevives || applyStatus) return;
        // The current game's complete revival (collisions, petrify, thorns, etc.) runs first.
        __instance.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Curse, 0.1f);
        __instance.refs.afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Hunger, 0.2f);
    }
}

[HarmonyPatch(typeof(Quicksave), "FinalizeRunSetup")]
internal static class ContinuedResumeFinished
{
    private static void Postfix()
    {
        RunCoordinator.ResumePrepared = false;
        TideSync.Tick();
        WeatherGrace.Tick();
    }
}
