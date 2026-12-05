using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;

namespace JuzuTracker;

[ModInitializer(nameof(Initialize))]
public static class MainFile
{
    public static void Initialize() => new Harmony("MichaelFarrelly.JuzuTracker").PatchAll(typeof(MainFile).Assembly);
}

[HarmonyPatch(typeof(RelicModel), nameof(RelicModel.ShowCounter), MethodType.Getter)]
internal static class ShowCounterPatch
{
    private static void Postfix(RelicModel __instance, ref bool __result)
    {
        if (__instance is JuzuBracelet)
            __result = true;
    }
}

[HarmonyPatch(typeof(RelicModel), nameof(RelicModel.DisplayAmount), MethodType.Getter)]
internal static class DisplayAmountPatch
{
    private static void Postfix(RelicModel __instance, ref int __result)
    {
        if (__instance is JuzuBracelet bracelet)
            __result = ActivationHistory.Count(bracelet);
    }
}
