using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace JuzuTracker;

internal readonly record struct Activation(int Player, int Acquired, int Floor);
internal sealed record SavedActivations(string Seed, HashSet<Activation> Fights);

[JsonSerializable(typeof(SavedActivations))]
internal sealed partial class CounterJsonContext : JsonSerializerContext;

[HarmonyPatch(typeof(RunManager), nameof(RunManager.Launch))]
internal sealed class ActivationHistory
{
    private static readonly ConditionalWeakTable<IRunState, ActivationHistory> Histories = new();
    private readonly SavedActivations _saved;
    private string? _path;

    private ActivationHistory(IRunState run)
    {
        _saved = new(run.Rng.StringSeed, []);
    }

    private static ActivationHistory For(IRunState run) =>
        Histories.GetValue(run, static state => new ActivationHistory(state));

    public static int Count(JuzuBracelet relic)
    {
        if (!relic.IsMutable || relic.Owner is not { } owner ||
            !Histories.TryGetValue(owner.RunState, out var history))
            return 0;

        int player = owner.RunState.GetPlayerSlotIndex(owner);
        return history._saved.Fights.Count(hit => hit.Player == player && hit.Acquired == relic.FloorAddedToDeck);
    }

    public static void Record(JuzuBracelet relic)
    {
        var owner = relic.Owner;
        var run = owner.RunState;
        int player = run.GetPlayerSlotIndex(owner);
        if (player < 0 || run.TotalFloor <= 0)
            return;

        var history = For(run);
        if (history._saved.Fights.Add(new(player, relic.FloorAddedToDeck, run.TotalFloor)))
            history.Write();
    }

    private static void Postfix(RunManager __instance, RunState __result)
    {
        if (!__instance.ShouldSave || !SaveManager.Instance.IsProfileInitialized)
            return;
        var type = __instance.NetService.Type;
        if (type is not (NetGameType.Singleplayer or NetGameType.Host or NetGameType.Client))
            return;

        var history = For(__result);
        string name = type == NetGameType.Singleplayer ? "singleplayer.json" : "multiplayer.json";
        try
        {
            history._path = ProjectSettings.GlobalizePath(SaveManager.Instance.GetProfileScopedPath("JuzuTracker/" + name));
            if (!File.Exists(history._path))
                return;

            SavedActivations? saved;
            using (var stream = File.OpenRead(history._path))
                saved = JsonSerializer.Deserialize(stream, CounterJsonContext.Default.SavedActivations);
            if (saved?.Seed != history._saved.Seed || saved.Fights is null)
                return;

            // A normal room checkpoint precedes its roll. The room will be evaluated again on load.
            int checkpointFloor = __result.TotalFloor;
            history._saved.Fights.UnionWith(saved.Fights.Where(hit => hit.Floor > 0 && hit.Floor <= checkpointFloor));
            if (saved.Fights.Count != history._saved.Fights.Count)
                history.Write();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"isJuzu could not read its counter file: {ex.GetType().Name}.");
        }
    }

    private void Write()
    {
        if (_path is null)
            return;

        string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            try
            {
                using (var stream = File.Create(temp))
                    JsonSerializer.Serialize(stream, _saved, CounterJsonContext.Default.SavedActivations);
                File.Move(temp, _path, overwrite: true);
            }
            finally
            {
                File.Delete(temp);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"isJuzu could not write its counter file: {ex.GetType().Name}.");
        }
    }
}
