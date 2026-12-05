using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace JuzuTracker;

[HarmonyPatch(typeof(UnknownMapPointOdds), nameof(UnknownMapPointOdds.Roll))]
internal static class UnknownRoomRoll
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var code = instructions.ToList();
        MethodInfo filter = AccessTools.Method(typeof(Hook), nameof(Hook.ModifyUnknownMapPointRoomTypes));
        MethodInfo rng = AccessTools.Method(typeof(Rng), nameof(Rng.NextFloat), [typeof(float)]);
        int filterIndex = code.FindIndex(i => i.Calls(filter));
        int drawIndex = code.FindIndex(i => i.Calls(rng));
        if (filterIndex < 0 || drawIndex <= filterIndex ||
            code.Count(i => i.Calls(filter)) != 1 || code.Count(i => i.Calls(rng)) != 1)
        {
            Log.Warn("isJuzu could not recognize the unknown-room roll.");
            return code;
        }

        var before = generator.DeclareLocal(typeof(IReadOnlySet<RoomType>));
        var after = generator.DeclareLocal(typeof(IReadOnlySet<RoomType>));
        code.InsertRange(drawIndex + 1, [
            new(OpCodes.Dup), new(OpCodes.Ldarg_0), new(OpCodes.Ldarg_2),
            new(OpCodes.Ldloc, before), new(OpCodes.Ldloc, after),
            CodeInstruction.Call(typeof(UnknownRoomRoll), nameof(Observe))
        ]);
        code.InsertRange(filterIndex + 1, [new(OpCodes.Dup), new(OpCodes.Stloc, after)]);
        code.InsertRange(filterIndex, [new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(code[filterIndex]), new(OpCodes.Stloc, before)]);
        return code;
    }

    private static void Observe(float draw, UnknownMapPointOdds odds, IRunState run,
        IReadOnlySet<RoomType> before, IReadOnlySet<RoomType> after)
    {
        // This runs inside the game's roll, so a failure must never reach it.
        try
        {
            if (TravelFeedback.IsTracking && ReferenceEquals(odds, run.Odds.UnknownMapPoint))
                TravelFeedback.Candidate = PreventingBracelet(draw, odds, run, before, after);
        }
        catch (Exception ex)
        {
            Log.Warn($"isJuzu could not evaluate the unknown-room roll: {ex.GetType().Name}.");
        }
    }

    private static JuzuBracelet? PreventingBracelet(float draw, UnknownMapPointOdds odds, IRunState run,
        IReadOnlySet<RoomType> before, IReadOnlySet<RoomType> after)
    {
        var alternate = RoomForDraw(draw, odds, before);
        if (alternate is not (RoomType.Monster or RoomType.Elite) || after.Contains(alternate))
            return null;

        JuzuBracelet? first = null;
        foreach (var model in run.IterateHookListeners(null))
        {
            switch (model)
            {
                case JuzuBracelet bracelet:
                    first ??= bracelet;
                    break;
                case GoldenCompass compass:
                    if (compass.GoldenPathAct == run.CurrentActIndex)
                        return null;
                    break;
                case Dowsing dowsing:
                    // Dowsing filters rooms only from game v0.114; before it, it is a plain quest.
                    if (FiltersRooms(dowsing) && dowsing.RoomsEntered >= Dowsing.maxRooms - 1)
                        return null;
                    break;
                case LanternKey:
                    if (run.CurrentActIndex == 2)
                        return null;
                    break;
                default:
                    // A custom filter might independently exclude this fight. Never call it a second time.
                    if (FiltersRooms(model))
                        return null;
                    break;
            }
        }

        return first;
    }

    private static bool FiltersRooms(AbstractModel model) =>
        model.GetType().GetMethod(nameof(AbstractModel.ModifyUnknownMapPointRoomTypes),
            [typeof(IReadOnlySet<RoomType>)])?.DeclaringType != typeof(AbstractModel);

    private static RoomType RoomForDraw(float draw, UnknownMapPointOdds odds, IReadOnlySet<RoomType> allowed)
    {
        float ceiling = 0;
        bool Matches(RoomType type, float chance)
        {
            if (!allowed.Contains(type) || chance < 0)
                return false;
            ceiling += chance;
            return draw <= ceiling;
        }

        if (Matches(RoomType.Monster, odds.MonsterOdds)) return RoomType.Monster;
        if (Matches(RoomType.Elite, odds.EliteOdds)) return RoomType.Elite;
        if (Matches(RoomType.Treasure, odds.TreasureOdds)) return RoomType.Treasure;
        if (Matches(RoomType.Shop, odds.ShopOdds)) return RoomType.Shop;
        return allowed.Contains(RoomType.Event) ? RoomType.Event : allowed.Min();
    }
}
