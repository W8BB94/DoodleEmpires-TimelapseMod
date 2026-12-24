using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(TimelapseMod), "Doodle Empires Timelapse", "1.0.0", "Community")]
[assembly: MelonGame(null, "Doodle Empires")]

public class TimelapseMod : MelonMod
{
    public static byte[] PendingSidecarBytes;
    public static string CurrentSavePath;

    public static byte[] LoadPendingSidecar()
    {
        byte[] b = PendingSidecarBytes;
        PendingSidecarBytes = null;
        return b;
    }

    public static byte[] TryLoadSidecarForCurrentSave()
    {
        if (string.IsNullOrEmpty(CurrentSavePath)) return null;
        string path = CurrentSavePath + ".detl";
        if (File.Exists(path))
        {
            try { return File.ReadAllBytes(path); } catch { }
        }
        return null;
    }

    public static void SaveSidecar(string savePath)
    {
        if (string.IsNullOrEmpty(savePath)) return;
        byte[] data = TimelapseRecorder.SerializeForSave();
        if (data == null || data.Length == 0) return;
        try
        {
            File.WriteAllBytes(savePath + ".detl", data);
        }
        catch (Exception ex)
        {
            MelonLogger.Warning("Failed to write timelapse sidecar: " + ex.Message);
        }
    }

    public override void OnInitializeMelon()
    {
        HarmonyLib.Harmony h = HarmonyInstance;
        PatchAllSafe(h);
        MelonLogger.Msg("Doodle Empires Timelapse mod loaded!");
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        TimelapseUI.CloseIfOpen();
        TimelapseBootstrap.TryAttachInWorldButton();
    }

    private void PatchAllSafe(HarmonyLib.Harmony h)
    {
        // Hook TilemapManager.ApplyCustomMap -> BeginNewWorld
        MethodInfo applyCustom = AccessTools.Method(typeof(TilemapManager), "ApplyCustomMap");
        if (applyCustom != null)
        {
            h.Patch(applyCustom, postfix: new HarmonyMethod(typeof(TimelapseMod), nameof(OnNewWorldPostfix)));
        }

        // Hook TilemapManager.ApplyLoadedData -> LoadOrInit
        MethodInfo applyLoaded = AccessTools.Method(typeof(TilemapManager), "ApplyLoadedData");
        if (applyLoaded != null)
        {
            h.Patch(applyLoaded, postfix: new HarmonyMethod(typeof(TimelapseMod), nameof(OnLoadedDataPostfix)));
        }

        // Hook drawCard.Update / turn advance via PickCard or Capture helper
        MethodInfo pickCard = AccessTools.Method(typeof(drawCard), "pickCard");
        if (pickCard != null)
        {
            h.Patch(pickCard, prefix: new HarmonyMethod(typeof(TimelapseMod), nameof(OnPickCardPrefix)));
        }

        // Hook camMovement.Update -> block camera movement while TimelapseUI is open
        MethodInfo camUpd = AccessTools.Method(typeof(camMovement), "Update");
        if (camUpd != null)
        {
            h.Patch(camUpd, prefix: new HarmonyMethod(typeof(TimelapseMod), nameof(BlockWhenTimelapseOpen)));
        }

        // Hook escButtons.Update -> block Escape pause menu while TimelapseUI is open
        MethodInfo escUpd = AccessTools.Method(typeof(escButtons), "Update");
        if (escUpd != null)
        {
            h.Patch(escUpd, prefix: new HarmonyMethod(typeof(TimelapseMod), nameof(BlockEscWhenTimelapseOpen)));
        }

        // Hook mouseBrush.IsPointerOverScreenSpaceUI -> treat TimelapseUI as UI
        MethodInfo uiCheck = AccessTools.Method(typeof(mouseBrush), "IsPointerOverScreenSpaceUI");
        if (uiCheck != null)
        {
            h.Patch(uiCheck, postfix: new HarmonyMethod(typeof(TimelapseMod), nameof(ForcePointerOverUI)));
        }

        // Hook saveData.SaveGame -> write sidecar .detl file next to the save
        MethodInfo saveGame = AccessTools.Method(typeof(saveData), "SaveGame");
        if (saveGame != null)
        {
            h.Patch(saveGame, postfix: new HarmonyMethod(typeof(TimelapseMod), nameof(OnSaveGamePostfix)));
        }
    }

    private static void OnNewWorldPostfix(TilemapManager __instance)
    {
        TimelapseRecorder.BeginNewWorld(__instance);
    }

    private static void OnLoadedDataPostfix(TilemapManager __instance, GameSaveData loadedData)
    {
        PendingSidecarBytes = TryLoadSidecarForCurrentSave();
        TimelapseRecorder.LoadOrInit(__instance, loadedData);
    }

    private static void OnPickCardPrefix(drawCard __instance)
    {
        if (__instance != null && __instance.tileMan != null)
        {
            TimelapseRecorder.CaptureCurrentTurn(__instance.tileMan, __instance.turnCount + 1);
        }
    }

    private static bool BlockWhenTimelapseOpen()
    {
        return !TimelapseUI.IsOpen;
    }

    private static bool BlockEscWhenTimelapseOpen()
    {
        if (TimelapseUI.IsOpen || TimelapseUI.ClosedThisFrame) return false;
        return true;
    }

    private static void ForcePointerOverUI(ref bool __result)
    {
        if (TimelapseUI.IsOpen) __result = true;
    }

    private static void OnSaveGamePostfix()
    {
        if (!string.IsNullOrEmpty(CurrentSavePath))
        {
            SaveSidecar(CurrentSavePath);
        }
    }
}
