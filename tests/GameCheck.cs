using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;

namespace JuzuTracker.Tests;

[ModInitializer(nameof(Load))]
public static class GameCheck
{
#if GAME_BEFORE_0_114
    private const int ResumedCount = 4;
#else
    private const int ResumedCount = 3;
#endif

    private static SceneTree Tree => (SceneTree)Engine.GetMainLoop();
    private static Control? Menu => Tree.Root.GetNodeOrNull<Control>("/root/Game/RootSceneContainer/MainMenu");

    public static void Load()
    {
        if (System.Environment.GetEnvironmentVariable("JUZU_CHECK_OUTPUT") is { } output)
            _ = Run(output);
    }

    private static async Task Run(string output)
    {
        try
        {
            await Until(() => Menu?.IsVisibleInTree() == true, "main menu");
            if (System.Environment.GetEnvironmentVariable("JUZU_CHECK_RESUME") == "1")
            {
                int resumedFlashes = 0;
                RunState? loaded = null;
                bool treasureEntered = false;
                RunManager.Instance.RoomEntered += () => treasureEntered = loaded?.CurrentRoom is TreasureRoom;
                SerializableRng? expectedRng = null;
                RunManager.Instance.RunStarted += state =>
                {
                    loaded = state;
                    state.Players.Single().Relics.OfType<JuzuBracelet>().Single().Flashed += (_, _) => resumedFlashes++;
                    var rng = new Rng(state.Rng.UnknownMapPoint.ToSerializable());
                    rng.NextFloat();
                    expectedRng = rng.ToSerializable();
                };
                Menu!.GetNode<NButton>("MainMenuTextButtons/ContinueButton").ForceClick();
                Label? counter = null;
                await Until(() => (counter = FindCounter())?.IsVisibleInTree() == true, "resumed bracelet");
                await Until(() => treasureEntered, "replayed treasure room");
                Require(loaded!.Rng.UnknownMapPoint.ToSerializable() == expectedRng, "Continue did not replay exactly one room draw");
                await RunManager.Instance.FadeIn(showTransition: false);
                Require(resumedFlashes == 0, "A restored room replayed its activation flash");
                Require(counter!.Text == ResumedCount.ToString(), $"Resumed counter reads {counter.Text}, expected {ResumedCount}");
                File.WriteAllText(Path.Combine(output, "resume.txt"), $"Continued into the last prevented fight from disk with native counter {ResumedCount}, one room draw and no duplicate flash.\n");
            }
            else
            {
                await CheckVisits(output);
            }
        }
        catch (Exception error)
        {
            File.WriteAllText(Path.Combine(output, "failure.txt"), error.ToString());
        }
        finally
        {
            NGame.Instance!.Quit();
        }
    }

    private static async Task CheckVisits(string output)
    {
        SaveManager.Instance.SetFtuesEnabled(false);
        const string seed = "BRACELETCHECK";
        var unlocks = new UnlockState([], [], 1);
        var actRng = new Rng(StringHelper.GetDeterministicHashCode(seed), "act_selection");
        var acts = ActModel.GetRandomList(actRng, unlocks, false).ToList();
        // The game's run start takes a player from v0.114 and a character before it.
#if GAME_BEFORE_0_114
        // That run takes its unlocks from the profile; one recorded run, like the unlock state above,
        // keeps the first-run script from forcing the unknown rooms.
        var ironclad = ModelDb.Character<Ironclad>();
        SaveManager.Instance.Progress.GetOrCreateCharacterStats(ironclad.Id).TotalLosses = 1;
        var run = await NGame.Instance!.StartNewSingleplayerRun(ironclad, true, acts, [], seed, GameMode.Standard);
        var player = run.Players.Single();
#else
        var player = Player.CreateForNewRun<Ironclad>(unlocks, 1);
        var run = await NGame.Instance!.StartNewSingleplayerRun(player, true, acts, [], seed, GameMode.Standard, false);
#endif
        await Until(() => NMapScreen.Instance?.IsOpen == true, "map");
        await RunManager.Instance.EnterRoomDebug(RoomType.RestSite);
        var juzu = await RelicCmd.Obtain<JuzuBracelet>(player);
        var compass = await RelicCmd.Obtain<GoldenCompass>(player);
        compass.GoldenPathAct = -1;
        int flashes = 0;
        juzu.Flashed += (_, _) => flashes++;
        await Until(() => FindCounter() is { Visible: true, Text: "0" }, "native zero counter");

        async Task Visit(string name, float monster, float elite, int expected, RoomType expectedRoom = RoomType.Treasure, bool photograph = false)
        {
            var odds = run.Odds.UnknownMapPoint;
            odds.MonsterOdds = monster;
            odds.EliteOdds = elite;
            odds.TreasureOdds = 1f;
            odds.ShopOdds = -1f;
            var point = (run.CurrentMapPoint ?? run.Map.StartingMapPoint).Children.First();
            point.PointType = MapPointType.Unknown;
            var expectedRng = new Rng(run.Rng.UnknownMapPoint.ToSerializable());
            expectedRng.NextFloat();
            if (!NMapScreen.Instance!.IsOpen)
                NMapScreen.Instance.Open();
            await NMapScreen.Instance.TravelToMapCoord(point.coord);
            if (photograph)
            {
                await Until(() => flashes == expected, "activation flash");
                var particles = NRun.Instance!.GlobalUi.AboveTopBarVfxContainer.GetChildren()
                    .Select(child => child.GetNodeOrNull<GpuParticles2D>("Particles"));
                Require(particles.Any(p => p?.Texture == juzu.Icon), "Missing native bracelet flash particles");
                await Frames(5);
                var centered = NRun.Instance!.GlobalUi.AboveTopBarVfxContainer.GetChildren().OfType<NRelicFlashVfx>()
                    .Select(vfx => vfx.GetNode<TextureRect>("Image1"))
                    .SingleOrDefault(image => image.Texture == juzu.Icon);
                Require(centered?.GetGlobalRect().GetCenter().DistanceTo(centered.GetViewportRect().GetCenter()) < 2f,
                    "Missing bracelet flash at the screen center");
                if (DisplayServer.GetName() != "headless")
                {
                    var image = NGame.Instance!.GetViewport().GetTexture().GetImage();
                    Require(image.SavePng(Path.Combine(output, "juzu-activation.png")) == Error.Ok, "Could not save screenshot");
                }
            }
            await Frames(32);
            var label = FindCounter();
            Require(label?.IsVisibleInTree() == true && label.Text == expected.ToString(),
                $"{name}: counter label {label?.Text}, expected {expected}");
            Require(flashes == expected, $"{name}: {flashes} flash events, expected {expected}");
            Require(run.Rng.UnknownMapPoint.ToSerializable() == expectedRng.ToSerializable(), $"{name}: expected one room draw");
            var room = run.CurrentRoom!.RoomType;
            Require(room == expectedRoom, $"{name}: expected {expectedRoom}, got {room}");
            if (room == RoomType.Treasure)
            {
                RunManager.Instance.TreasureRoomRelicSynchronizer.SkipRelicLocally();
                await Frames(3);
            }
            File.AppendAllText(Path.Combine(output, "visits.txt"), $"{name}: {room}, counter {expected}, flashes {flashes}, one draw.\n");
        }

        await Visit("Monster prevented", 1f, -1f, 1, photograph: true);
        float nextDraw = new Rng(run.Rng.UnknownMapPoint.ToSerializable()).NextFloat();
        Require(nextDraw > 0f, "Natural treasure control requires a positive roll");
        await Visit("Natural treasure", nextDraw / 2f, -1f, 1);
        var dowsing = run.CreateCard<Dowsing>(player);
        await CardPileCmd.Add(dowsing, PileType.Deck, skipVisuals: true);
        dowsing.RoomsEntered = 2;
#if GAME_BEFORE_0_114
        // Juzu Bracelet removes elites only on v0.114 and later, so an elite roll is a real fight here.
        await Visit("Monster prevented with inactive Dowsing", 1f, -1f, 2);
#else
        await Visit("Elite prevented with inactive Dowsing", -1f, 1f, 2);
#endif
        Require(dowsing.RoomsEntered == 3, "Dowsing must be one room from its end");
#if GAME_BEFORE_0_114
        // Dowsing filters no rooms before v0.114, so the bracelet still prevents this fight.
        await Visit("Monster prevented beside nearly finished Dowsing", 1f, -1f, 3);
#else
        await Visit("Active Dowsing prevents combat", 1f, -1f, 2);
        Require(player.Deck.Cards.Any(card => card is Abundance), "Dowsing did not complete");
#endif
        compass.GoldenPathAct = run.CurrentActIndex;
        await Visit("Golden Compass forces an event", 1f, -1f, ResumedCount - 1, RoomType.Event);
        compass.GoldenPathAct = -1;
        await Visit("Monster prevented before Continue", 1f, -1f, ResumedCount);
    }

    private static Label? FindCounter() => Tree.Root.FindChildren("*", "Control", true, false)
        .OfType<NRelicInventoryHolder>().FirstOrDefault(holder => holder.Relic?.Model is JuzuBracelet)
        ?.GetNode<Label>("%AmountLabel");

    private static async Task Until(Func<bool> condition, string description)
    {
        for (int frame = 0; !condition(); frame++)
        {
            Require(frame < 600, $"Timed out waiting for {description}");
            await Frames(1);
        }
    }

    private static async Task Frames(int count)
    {
        for (int i = 0; i < count; i++)
            await Tree.ToSignal(Tree, SceneTree.SignalName.ProcessFrame);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
