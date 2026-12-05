using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace JuzuTracker;

[HarmonyPatch(typeof(RunManager), nameof(RunManager.EnterMapPointInternal))]
internal static class TravelFeedback
{
    internal static bool IsTracking { get; private set; }
    internal static JuzuBracelet? Candidate { private get; set; }
    private static JuzuBracelet? awaitingFlash;
    private const float CenterFlashScale = 2.5f;

    private static void Prefix(MapPointType pointType, AbstractRoom? preFinishedRoom)
    {
        Candidate = null;
        awaitingFlash = null;
        IsTracking = pointType == MapPointType.Unknown && preFinishedRoom == null;
    }

    private static async Task Postfix(Task __result, bool saveGame)
    {
        JuzuBracelet? bracelet;
        try
        {
            await __result;
            bracelet = Candidate;
        }
        finally
        {
            Candidate = null;
            IsTracking = false;
        }

        if (bracelet == null)
            return;
        // The returned task replaces the game's own, so a failure here must not fault it.
        try
        {
            Track(bracelet, saveGame);
        }
        catch (Exception ex)
        {
            Log.Warn($"isJuzu could not record an activation: {ex.GetType().Name}.");
        }
    }

    private static void Track(JuzuBracelet bracelet, bool saveGame)
    {
        var entry = bracelet.Owner.RunState.CurrentMapPointHistoryEntry;
        if (entry?.MapPointType != MapPointType.Unknown || entry.Rooms.Count == 0 ||
            entry.Rooms[0].RoomType is RoomType.Monster or RoomType.Elite or RoomType.Boss)
            return;

        ActivationHistory.Record(bracelet);
        NotifyAmountChanged(bracelet);
        // Continue reconstructs the current room from its pre-roll checkpoint.
        if (saveGame)
            awaitingFlash = bracelet;
    }

    // Vanilla counting relics use this protected notification to refresh the inventory label.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "InvokeDisplayAmountChanged")]
    private static extern void NotifyAmountChanged(RelicModel relic);

    [HarmonyPatch(typeof(RunManager), nameof(RunManager.FadeIn))]
    private static class FadeInPatch
    {
        private static async Task Postfix(Task __result)
        {
            var bracelet = awaitingFlash;
            awaitingFlash = null;
            await __result;
            try
            {
                if (bracelet != null && bracelet.Owner.Relics.Contains(bracelet))
                {
                    bracelet.Flash();
                    FlashAtCenter(bracelet);
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"isJuzu could not flash the bracelet: {ex.GetType().Name}.");
            }
        }

        private static void FlashAtCenter(RelicModel relic)
        {
            var container = NRun.Instance?.GlobalUi.AboveTopBarVfxContainer;
            var vfx = NRelicFlashVfx.Create(relic);
            if (container == null || vfx == null)
                return;
            container.AddChildSafely(vfx);
            vfx.Scale = Vector2.One * CenterFlashScale;
            // The effect is laid out to rise above a creature's head, so its images sit above its origin.
            var image = vfx.GetNodeOrNull<Control>("Image1");
            var imageCenter = image == null ? Vector2.Zero : image.Position + image.Size / 2;
            vfx.GlobalPosition = container.GetViewportRect().GetCenter() - imageCenter * CenterFlashScale;
        }
    }
}
