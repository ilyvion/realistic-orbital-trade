using DevTools.Testing;
using RealisticOrbitalTrade.Comps;
using RealisticOrbitalTrade.HaulHelpers;
using RimWorld.Planet;
using Verse.AI;

namespace RealisticOrbitalTrade.Tests;

// A colony with a powered trade beacon, a home area to load from and two colonists, plus a
// bulk-goods trader in orbit, for the end-to-end trade tests. Time is advanced by ticking the game
// directly, so a run doesn't depend on the game speed; each wait ticks in batches until a condition
// holds, with a tick timeout. Trades go through TradeShip.TryOpenComms, the dialog's tradeables and
// TradeDeal.TryExecute rather than setting TradeAgreement fields, so the patches under test run.
// Disposing puts back everything a test
// touched, so the next test on the same map and world sees none of it: settings, autosave interval,
// shuttle capacity, home area, quests, letters, items, shuttles, pawns and the traders.
#pragma warning disable CA1506 // CA1506: Avoid excessive class coupling
internal sealed class TradeScene : IDisposable
{
    private const int TicksPerFrame = 60;
    private const int TradeTimeoutTicks = 20000;

    // Far enough out that no autosave happens during a test. Saving the shared test world logs
    // warnings about what earlier tests removed, which would fail whichever test it lands in.
    private const float NoAutosaveIntervalDays = 1000f;

    private const ulong SceneRandSeed = 1218943160;

    // How far from a walled off stack a colonist moved out of its ring can end up.
    private const float RingClearanceRadius = 8f;

    // How far from a walled in shuttle's center a colonist moved out of its room can end up.
    private const float RoomClearanceRadius = 15f;

    // How many cells out from a shuttle the walls of its room are.
    private const int RoomWallDistance = 2;

    private const float LandingSpotSearchRadius = 12f;

    private static readonly Harmony landingSpotHarmony = new(LandingSpotHarmonyId);
    private static readonly Queue<IntVec3> reservedLandingSpots = new();

    private const string LandingSpotHarmonyId =
        "RealisticOrbitalTrade.Tests.TradeScene.LandingSpot";

    private bool landingSpotsPatched;

    private readonly SettingsSnapshot previousSettings = SettingsSnapshot.Capture();
    private readonly CompProperties_Transporter shuttleTransporter =
        TransportShipDefOf.Ship_Shuttle.shipThing.GetCompProperties<CompProperties_Transporter>();
    private readonly float previousShuttleCapacity;
    private readonly TimeSpeed previousTimeSpeed = Find.TickManager.CurTimeSpeed;
    private readonly float previousAutosaveIntervalDays = Prefs.AutosaveIntervalDays;
    private readonly List<Thing> spawned = [];

    // Kept apart from spawned, whose pawns the scene treats as colonists.
    private readonly List<Pawn> spawnedAnimals = [];

    // Haul helpers put on the map without a trade; removed whether alive, dead or recruited.
    private readonly List<Pawn> spawnedHaulHelpers = [];
    private readonly List<IntVec3> homeCellsAdded = [];
    private readonly HashSet<TransportShip> shipsBefore =
    [
        .. Find.TransportShipManager.AllTransportShips,
    ];
    private readonly HashSet<Letter> lettersBefore = [.. Find.LetterStack.LettersListForReading];
    private readonly List<TradeShip> otherTraders = [];
    private Map? otherMap;
    private Settlement? otherColony;
    private int ticked;

    // The game draws from Rand every frame as well as every tick, and how many frames pass depends
    // on wall-clock time, so the scene keeps its own random state, starting from the same seed in
    // every test, and sets it aside while a frame passes.
    private ulong randStateOutsideScene;
    private ulong sceneRandState;
    private bool sceneRandSetAside;

    // The storyteller setting before the scene turned it off, put back in Dispose.
    private readonly bool storytellerWasEnabled;

    // The random mental state setting before the scene turned it off, put back in Dispose.
    private readonly bool randomMentalStatesWereEnabled;

    // The orbital traders' standing and haul helper state before the scene, put back in Dispose.
    private readonly HaulHelperState previousHaulHelperState = HaulHelperState.Capture();

    internal Map Map { get; }
    internal ThingDef SilverDef { get; } = RimWorld.ThingDefOf.Silver;
    internal TradeShip TradeShip { get; }
    internal TradeAgreement? TradeAgreement { get; private set; }
    internal Sale? CurrentSale { get; private set; }

    // The colonist who trades for the colony.
    internal Pawn Negotiator => spawned.OfType<Pawn>().First();

    internal IEnumerable<TransportShip> ToTraderShuttles =>
        TradeAgreement?.ToTraderTransportShips ?? [];

    internal bool AllToTraderShuttlesHaveLanded =>
        ToTraderShuttles.Any() && ToTraderShuttles.All(ship => ship.shipThing.Spawned);

    // The haul helpers on the map, held prisoner or not.
    internal List<Pawn> HaulHelpersOnMap =>
        [.. Map.mapPawns.AllPawnsSpawned.Where(HaulHelperUtility.IsHaulHelper)];

    // Runs on the mod's default settings unless the test passes its own, with a bulk goods trader
    // unless it names another kind.
    internal TradeScene(
        Map map,
        SettingsSnapshot? settings = null,
        string traderKind = "Orbital_BulkGoods"
    )
    {
        Map = map;
        randStateOutsideScene = Rand.StateCompressed;
        Rand.StateCompressed = SceneRandSeed;
        Expect.IsNull(FindTradeQuest(), "An earlier test leaked a trade quest");
        Expect.IsEmpty(
            RealisticOrbitalTradeGameComponent.Current.ActiveTradeAgreements,
            "An earlier test leaked a trade agreement"
        );
        Expect.IsEmpty(
            map.listerThings.AllThings.Where(t => t.def.category == ThingCategory.Item),
            "An earlier test leaked items onto the map"
        );
        Expect.IsEmpty(
            map.listerThings.AllThings.Where(t => t.TryGetComp<CompTradeShuttle>() != null),
            "An earlier test leaked trade shuttles onto the map"
        );
        Expect.IsEmpty(
            map.mapPawns.FreeColonistsSpawned,
            "An earlier test leaked colonists onto the map"
        );
        Expect.IsEmpty(
            Find.WindowStack.Windows.OfType<Dialog_MessageBox>(),
            "An earlier test left a message box open"
        );
        Expect.IsEmpty(
            map.mapPawns.AllPawnsSpawned.Where(HaulHelperUtility.IsHaulHelper),
            "An earlier test leaked haul helpers onto the map"
        );
        previousShuttleCapacity = shuttleTransporter.massCapacity;

        // Only the test advances time, so the game's own ticking can't land between two of its ticks.
        Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
        // Random incidents (visitor groups and their gifts among them) put silver and pawns on the map
        // mid-test, so the storyteller stays off while a scene runs.
        storytellerWasEnabled = DebugSettings.enableStoryteller;
        DebugSettings.enableStoryteller = false;
        Find.Storyteller.incidentQueue.Clear();
        // Colonists in a mental break or a social fight don't work and walk through forbidden doors.
        randomMentalStatesWereEnabled = DebugSettings.enableRandomMentalStates;
        DebugSettings.enableRandomMentalStates = false;
        Prefs.AutosaveIntervalDays = NoAutosaveIntervalDays;
        (settings ?? SettingsSnapshot.Defaults).Apply();

        var center = map.Center;
        foreach (var cell in CellRect.CenteredOn(center, 12))
        {
            if (!map.areaManager.Home[cell])
            {
                map.areaManager.Home[cell] = true;
                homeCellsAdded.Add(cell);
            }
        }

        var beacon = GenSpawn.Spawn(
            ThingMaker.MakeThing(RimWorld.ThingDefOf.OrbitalTradeBeacon),
            center,
            map
        );
        beacon.SetFaction(Faction.OfPlayer);
        beacon.TryGetComp<CompPowerTrader>().PowerOn = true;
        spawned.Add(beacon);

        for (var i = 0; i < 2; i++)
        {
            var pawn = GenerateCapableColonist();
            var cell = CellFinder.RandomClosewalkCellNear(
                center + new IntVec3(-3 + i, 0, 3),
                map,
                8
            );
            _ = GenSpawn.Spawn(pawn, cell, map);
            for (var hour = 0; hour < 24; hour++)
            {
                pawn.timetable.SetAssignment(hour, TimeAssignmentDefOf.Anything);
            }
            spawned.Add(pawn);
        }

        TradeShip = new TradeShip(DefDatabase<TraderKindDef>.GetNamed(traderKind));
        map.passingShipManager.AddShip(TradeShip);
        TradeShip.GenerateThings();
    }

    // Lets a frame pass without the game's per-frame work drawing from the scene's random state.
    private IEnumerator NextFrame()
    {
        sceneRandState = Rand.StateCompressed;
        Rand.StateCompressed = randStateOutsideScene;
        sceneRandSetAside = true;
        yield return null;
        randStateOutsideScene = Rand.StateCompressed;
        Rand.StateCompressed = sceneRandState;
        sceneRandSetAside = false;
    }

    // Random colonists can be unable to trade or haul, which would make the sale depend on luck. A
    // negotiator who talks or hears poorly gets a message box with every trade dialog.
    private static Pawn GenerateCapableColonist()
    {
        Pawn pawn;
        do
        {
            pawn = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
        } while (
            StatDefOf.TradePriceImprovement.Worker.IsDisabledFor(pawn)
            || pawn.WorkTypeIsDisabled(WorkTypeDefOf.Hauling)
            || pawn.health.capacities.GetLevel(PawnCapacityDefOf.Talking) < 0.95f
            || pawn.health.capacities.GetLevel(PawnCapacityDefOf.Hearing) < 0.95f
        );
        return pawn;
    }

    // Puts an extra colonist on the map, cleaned up with the rest of the scene.
    internal Pawn SpawnPawn()
    {
        var pawn = GenerateCapableColonist();
        var cell = CellFinder.RandomClosewalkCellNear(Map.Center + new IntVec3(3, 0, 3), Map, 8);
        _ = GenSpawn.Spawn(pawn, cell, Map);
        spawned.Add(pawn);
        return pawn;
    }

    private void DestroySpawnedHaulHelpers()
    {
        foreach (var pawn in spawnedHaulHelpers)
        {
            if (pawn.Corpse is { Destroyed: false } corpse)
            {
                corpse.Destroy();
            }
            else if (!pawn.Destroyed)
            {
                // A destroyed colonist breaks vanilla removing its unused ideoligion later on.
                if (pawn.Faction == Faction.OfPlayer)
                {
                    pawn.SetFaction(null);
                }
                pawn.Destroy();
            }
        }
    }

    // Puts a haul helper on the map, without a trade.
    internal Pawn SpawnHaulHelper()
    {
        var pawn = HaulHelperUtility.GenerateHaulHelper(HaulHelperUtility.GetOrCreateFaction());
        var cell = CellFinder.RandomClosewalkCellNear(Map.Center + new IntVec3(3, 0, 3), Map, 8);
        _ = GenSpawn.Spawn(pawn, cell, Map);
        spawnedHaulHelpers.Add(pawn);
        return pawn;
    }

    // Makes a healthy, unnamed, unbonded pawn of this kind and age, so pawns made alike are traded
    // as one row.
    internal static Pawn GenerateAnimal(
        PawnKindDef kind,
        Gender gender,
        float ageYears = 3f,
        Faction? faction = null
    )
    {
        var pawn = PawnGenerator.GeneratePawn(
            new PawnGenerationRequest(
                kind,
                faction,
                forceGenerateNewPawn: true,
                canGeneratePawnRelations: false,
                fixedGender: gender
            )
        );
        pawn.ageTracker.AgeBiologicalTicks = (long)(ageYears * GenDate.TicksPerYear);
        return pawn;
    }

    // Puts a colony animal on the map, cleaned up with the rest of the scene.
    internal Pawn SpawnAnimal(PawnKindDef kind, Gender gender)
    {
        var pawn = GenerateAnimal(kind, gender, faction: Faction.OfPlayer);
        var cell = CellFinder.RandomClosewalkCellNear(Map.Center + new IntVec3(3, 0, 3), Map, 8);
        _ = GenSpawn.Spawn(pawn, cell, Map);
        spawnedAnimals.Add(pawn);
        return pawn;
    }

    // Sends a colonist to an empty second map, removed with the rest of the scene.
    internal void MoveToOtherMap(Pawn pawn)
    {
        otherMap ??= PocketMapUtility.GeneratePocketMap(
            new IntVec3(30, 1, 30),
            new MapGeneratorDef
            {
                defName = "ROT_TestOtherMap",
                genSteps = [],
                pocketMapProperties = new()
                {
                    biome = new BiomeDef
                    {
                        defName = "ROT_TestOtherMap",
                        baseWeatherCommonalities =
                        [
                            new() { weather = WeatherDefOf.Clear, commonality = 1f },
                        ],
                    },
                },
            },
            null,
            Map
        );
        pawn.DeSpawn();
        _ = GenSpawn.Spawn(pawn, otherMap.Center, otherMap);
    }

    // Sends a pawn to an empty map of a second colony on its own world tile, removed with the rest
    // of the scene. Unlike the pocket map of MoveToOtherMap, a shuttle can land on it.
    internal void MoveToOtherColony(Pawn pawn)
    {
        if (otherColony == null)
        {
            otherColony = (Settlement)WorldObjectMaker.MakeWorldObject(WorldObjectDefOf.Settlement);
            otherColony.SetFaction(Faction.OfPlayer);
            otherColony.Tile = TileFinder.RandomSettlementTileFor(Faction.OfPlayer);
            otherColony.Name = "ROT_TestOtherColony";
            Find.WorldObjects.Add(otherColony);
            _ = MapGenerator.GenerateMap(
                new IntVec3(30, 1, 30),
                otherColony,
                new MapGeneratorDef { defName = "ROT_TestOtherColony", genSteps = [] }
            );
        }
        var map = otherColony.Map;
        pawn.DeSpawn();
        _ = GenSpawn.Spawn(pawn, map.Center, map);
    }

    private void RemoveOtherColony()
    {
        if (otherColony == null)
        {
            return;
        }
        if (otherColony.HasMap)
        {
            Current.Game.DeinitAndRemoveMap(otherColony.Map, false);
        }
        otherColony.Destroy();
        Current.Game.CurrentMap = Map;
    }

    internal void ReturnFromOtherMap(Pawn pawn)
    {
        pawn.DeSpawn();
        var cell = CellFinder.RandomClosewalkCellNear(Map.Center + new IntVec3(3, 0, 3), Map, 8);
        _ = GenSpawn.Spawn(pawn, cell, Map);
    }

    // Puts a powered colony building this far from the beacon, cleaned up with the rest of the
    // scene.
    internal Thing SpawnBuilding(ThingDef def, IntVec3 offsetFromBeacon)
    {
        var building = GenSpawn.Spawn(
            ThingMaker.MakeThing(def),
            Map.Center + offsetFromBeacon,
            Map
        );
        building.SetFaction(Faction.OfPlayer);
        if (building.TryGetComp<CompPowerTrader>() is { } power)
        {
            power.PowerOn = true;
        }
        spawned.Add(building);
        return building;
    }

    // Puts a second bulk-goods trader in orbit, sent away with the rest of the scene.
    internal TradeShip AddTrader()
    {
        var trader = new TradeShip(DefDatabase<TraderKindDef>.GetNamed("Orbital_BulkGoods"));
        Map.passingShipManager.AddShip(trader);
        trader.GenerateThings();
        otherTraders.Add(trader);
        return trader;
    }

    // Opens comms with another trader and reports how much of the colony's stock of this def its
    // trade dialog offers for sale, then closes the dialog without trading.
    internal int OfferedForSaleTo(TradeShip trader, ThingDef def)
    {
        trader.TryOpenComms(spawned.OfType<Pawn>().First());
        return OfferedInOpenDialog(def);
    }

    // Opens the renegotiation dialog the way RenegotiateSale does and reports how much of the
    // colony's stock of this def it offers for sale, then closes it without changing the deal.
    internal int OfferedInRenegotiation(ThingDef def)
    {
        var agreement = TradeAgreement!;
        Utils.BeginRenegotiation(agreement);
        agreement.tradeShip.TryOpenComms(agreement.negotiator);
        return OfferedInOpenDialog(def);
    }

    // Opens the renegotiation dialog the way RenegotiateSale does and reports the amount agreed on
    // each row holding the colony's stock of this def and the silver the deal pays, then closes it
    // without changing the deal.
    internal (List<int> rows, int silverOwed) DealInRenegotiation(ThingDef def)
    {
        var agreement = TradeAgreement!;
        Utils.BeginRenegotiation(agreement);
        agreement.tradeShip.TryOpenComms(agreement.negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Renegotiating didn't reopen the trade dialog");
        if (dialog == null)
        {
            Utils.EndRenegotiation();
            return ([], 0);
        }
        var deal = TradeSession.deal;
        deal.UpdateCurrencyCount();
        List<int> rows =
        [
            .. deal
                .AllTradeables.Where(t => t.ThingDef == def && t.thingsColony.Count > 0)
                .Select(t => t.CountToTransfer),
        ];
        var silverOwed = deal.CurrencyTradeable.CountToTransfer;
        dialog.Close(doCloseSound: false);
        return (rows, silverOwed);
    }

    // Opens the renegotiation dialog the way RenegotiateRowOf does, sets the row holding this thing
    // to sell this many and reports the silver the deal then pays and the row's current price per
    // unit, then closes it without changing the deal.
    internal (int silverOwed, float currentUnitPrice) PreviewRenegotiatedRowOf(
        Thing rowThing,
        int sellCount
    ) =>
        ReadRenegotiatedRowOf(
            rowThing,
            (0, 0f),
            (deal, row) =>
            {
                row.ForceTo(-sellCount);
                deal.UpdateCurrencyCount();
                return (
                    deal.CurrencyTradeable.CountToTransfer,
                    row.GetPriceFor(TradeAction.PlayerSells)
                );
            }
        );

    // Opens the renegotiation dialog the way RenegotiateRowOf does and reports what read gets from
    // the row holding this thing, or fallback without one, then closes it without changing the
    // deal.
    internal T ReadRenegotiatedRowOf<T>(
        Thing rowThing,
        T fallback,
        Func<TradeDeal, Tradeable, T> read
    )
    {
        var agreement = TradeAgreement!;
        Utils.BeginRenegotiation(agreement);
        agreement.tradeShip.TryOpenComms(agreement.negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Renegotiating didn't reopen the trade dialog");
        if (dialog == null)
        {
            Utils.EndRenegotiation();
            return fallback;
        }
        var deal = TradeSession.deal;
        var row = deal.AllTradeables.FirstOrDefault(t => t.thingsColony.Contains(rowThing));
        Expect.IsNotNull(row, $"{rowThing.LabelCap} isn't on any row of the renegotiation");
        var result = row != null ? read(deal, row) : fallback;
        dialog.Close(doCloseSound: false);
        return result;
    }

    // Opens comms with the trader and reports what read gets from the trade dialog, or fallback
    // without one, then closes it without trading.
    internal T ReadNewTradeDialog<T>(T fallback, Func<Dialog_Trade, T> read)
    {
        TradeShip.TryOpenComms(spawned.OfType<Pawn>().First());
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Comms didn't open the trade dialog");
        if (dialog == null)
        {
            return fallback;
        }
        var result = read(dialog);
        dialog.Close(doCloseSound: false);
        return result;
    }

    // Opens the renegotiation dialog the way RenegotiateSale does and reports what read gets from
    // it, or fallback without one, then closes it without changing the deal.
    internal T ReadRenegotiationDialog<T>(T fallback, Func<Dialog_Trade, T> read)
    {
        var agreement = TradeAgreement!;
        Utils.BeginRenegotiation(agreement);
        agreement.tradeShip.TryOpenComms(agreement.negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Renegotiating didn't reopen the trade dialog");
        if (dialog == null)
        {
            Utils.EndRenegotiation();
            return fallback;
        }
        var result = read(dialog);
        dialog.Close(doCloseSound: false);
        return result;
    }

    private static int OfferedInOpenDialog(ThingDef def)
    {
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Comms didn't open the trade dialog");
        if (dialog == null)
        {
            return 0;
        }
        var offered = TradeSession
            .deal.AllTradeables.Where(t => t.ThingDef == def)
            .Sum(t => t.CountHeldBy(Transactor.Colony));
        dialog.Close(doCloseSound: false);
        return offered;
    }

    // Opens comms, hires this many haul helpers without trading anything else and accepts, then
    // answers the confirmation accepting asks for. Returns whether it asked; the trade dialog is
    // closed afterwards either way.
    internal bool HireOnlyHaulHelpers(int count, bool confirm)
    {
        TradeShip.TryOpenComms(Negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        TradeAgreement = TradeShipData.tradeAgreementForQuest;
        Expect.IsNotNull(dialog, "Comms didn't open the trade dialog");
        if (dialog == null)
        {
            return false;
        }

        var deal = TradeSession.deal;
        var helperRow = deal.AllTradeables.OfType<Tradeable_HaulHelpers>().FirstOrDefault();
        Expect.IsNotNull(helperRow, "The trade dialog doesn't offer haul helpers");
        helperRow?.ForceTo(count);
        deal.UpdateCurrencyCount();

        var accepted = deal.TryExecute(out _);
        var text = "RealisticOrbitalTrade.ConfirmOnlyHaulHelpers".Translate();
        var box = Find
            .WindowStack.Windows.OfType<Dialog_MessageBox>()
            .FirstOrDefault(b => b.text == text);
        Expect.IsFalse(accepted, "Hiring only haul helpers was accepted without asking");
        if (box != null)
        {
            if (confirm)
            {
                box.buttonAAction();
            }
            _ = Find.WindowStack.TryRemove(box, doCloseSound: false);
        }

        dialog.Close(doCloseSound: false);
        TradeSession.Close();
        return box != null;
    }

    // Sells this many to another trader through its trade dialog and accepts.
    internal void SellTo(TradeShip trader, ThingDef def, int count)
    {
        trader.TryOpenComms(spawned.OfType<Pawn>().First());
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Comms didn't open the trade dialog");
        if (dialog != null)
        {
            _ = SellInOpenDialog(dialog, def, count);
        }
    }

    // Makes one shuttle able to carry only this much, so a modest sale needs several.
    internal void LimitShuttleCapacity(float kilograms) =>
        shuttleTransporter.massCapacity = kilograms;

    // Places the goods loose on the map next to the beacon, or at an offset from it if given, in as
    // many stacks as they need.
    internal void PlaceOnMap(ThingDef def, int count, IntVec3? offsetFromBeacon = null)
    {
        var center = Map.Center + (offsetFromBeacon ?? new IntVec3(2, 0, 0));
        while (count > 0)
        {
            var thing = ThingMaker.MakeThing(def);
            thing.stackCount = Math.Min(count, def.stackLimit);
            count -= thing.stackCount;
            _ = GenPlace.TryPlaceThing(thing, center, Map, ThingPlaceMode.Near);
            spawned.Add(thing);
        }
    }

    // Has the scene clean up a thing the test put on the map itself.
    internal void Track(Thing thing) => spawned.Add(thing);

    // Walls in every stack of the def on the map, leaving a forbidden door colonists can't pass in
    // the ring if asked for one.
    internal void WallOffStacksOf(ThingDef def, bool withForbiddenDoor)
    {
        foreach (var stack in Map.listerThings.ThingsOfDef(def).ToList())
        {
            WallOff(stack, withForbiddenDoor);
        }
    }

    internal void WallOff(Thing stack, bool withForbiddenDoor = false)
    {
        MoveColonistsOutOfRing(stack);
        var doorCell = withForbiddenDoor ? DoorCellOf(stack) : IntVec3.Invalid;
        foreach (var cell in GenAdj.CellsAdjacent8Way(stack))
        {
            var isDoor = cell == doorCell;
            var building = GenSpawn.Spawn(
                ThingMaker.MakeThing(
                    isDoor ? RimWorld.ThingDefOf.Door : RimWorld.ThingDefOf.Wall,
                    RimWorld.ThingDefOf.Steel
                ),
                cell,
                Map
            );
            building.SetFaction(Faction.OfPlayer);
            if (isDoor)
            {
                building.SetForbidden(true, warnOnFail: false);
            }
            spawned.Add(building);
        }
    }

    private static bool IsInTheWayOfARoom(Thing thing) =>
        thing.def.category is ThingCategory.Item or ThingCategory.Building;

    // Has the next shuttles land on clear spots in the home area, each with room for WallInRoomAround.
    // The game lands a shuttle by any colony building, where its room's walls could hit that
    // building, another shuttle or goods. Call this once the goods are on the map.
    internal void ReserveLandingSpotsWithRoomForWalls(int count)
    {
        var size = RimWorld.ThingDefOf.Shuttle.Size;
        var roomRadius = (Math.Max(size.x, size.z) / 2) + RoomWallDistance;
        List<CellRect> rooms = [];
        foreach (
            var cell in GenRadial.RadialCellsAround(Map.Center, LandingSpotSearchRadius, false)
        )
        {
            if (rooms.Count == count)
            {
                break;
            }

            var room = CellRect.CenteredOn(cell, roomRadius);
            if (
                room.InBounds(Map)
                && !rooms.Any(room.Overlaps)
                && room.Cells.All(roomCell =>
                    Map.areaManager.Home[roomCell]
                    && roomCell.Standable(Map)
                    && !roomCell.GetThingList(Map).Any(IsInTheWayOfARoom)
                )
            )
            {
                rooms.Add(room);
                reservedLandingSpots.Enqueue(cell);
            }
        }
        Expect.AreEqual(count, rooms.Count, "There's no clear ground for the shuttles' rooms");

        landingSpotsPatched = true;
        _ = landingSpotHarmony.Patch(
            AccessTools.Method(
                typeof(DropCellFinder),
                nameof(DropCellFinder.GetBestShuttleLandingSpot),
                [typeof(Map), typeof(Faction), typeof(Thing).MakeByRefType()]
            ),
            prefix: new HarmonyMethod(typeof(TradeScene), nameof(LandOnReservedSpot))
        );
    }

    private static bool LandOnReservedSpot(ref IntVec3 __result, out Thing? firstBlockingThing)
    {
        firstBlockingThing = null;
        if (reservedLandingSpots.Count == 0)
        {
            return true;
        }

        __result = reservedLandingSpots.Dequeue();
        return false;
    }

    internal static void ExpectShuttlesLandedOnReservedSpots() =>
        Expect.IsEmpty(reservedLandingSpots, "A shuttle landed on a spot the game picked");

    // Walls in this shuttle with a one-cell walkway around it, holding this colonist and stack, and
    // moves every other colonist out, so each side of the wall has its own loaders.
    internal void WallInRoomAround(Thing shuttle, Pawn occupant, Thing stack)
    {
        var walkway = shuttle.OccupiedRect().ExpandedBy(RoomWallDistance - 1);
        var ring = walkway.ExpandedBy(1);
        var blockers = ring
            .Cells.SelectMany(cell => cell.GetThingList(Map))
            .Where(thing => thing != shuttle && IsInTheWayOfARoom(thing))
            .Select(thing => $"{thing} at {thing.Position}{DescribeDeath(thing)}")
            .ToList();
        Expect.IsEmpty(
            blockers,
            $"In the way of the room around {shuttle} at {shuttle.Position}: {string.Join(", ", blockers)}"
        );
        if (blockers.Count > 0)
        {
            return;
        }

        foreach (var pawn in spawned.OfType<Pawn>().Where(pawn => pawn != occupant).ToList())
        {
            if (ring.Contains(pawn.Position) || ring.Contains(pawn.pather.nextCell))
            {
                MoveColonist(
                    pawn,
                    GenRadial
                        .RadialCellsAround(ring.CenterCell, RoomClearanceRadius, useCenter: false)
                        .First(cell =>
                            !ring.Contains(cell)
                            && cell.Standable(Map)
                            && cell.GetFirstItem(Map) == null
                            && cell.GetFirstPawn(Map) == null
                        )
                );
            }
        }

        // The occupant goes in first, since it can be a pawn standing where a wall goes.
        var freeCells = walkway.EdgeCells.Where(cell => cell.Standable(Map)).ToList();
        MoveColonist(occupant, freeCells[0]);

        foreach (var cell in ring.EdgeCells)
        {
            var wall = GenSpawn.Spawn(
                ThingMaker.MakeThing(RimWorld.ThingDefOf.Wall, RimWorld.ThingDefOf.Steel),
                cell,
                Map
            );
            wall.SetFaction(Faction.OfPlayer);
            spawned.Add(wall);
        }

        stack.DeSpawn();
        _ = GenSpawn.Spawn(stack, freeCells[1], Map);
    }

    // Who a corpse was, whether the scene spawned them, and the injuries and their sources they died
    // with, for a test failure message.
    private string DescribeDeath(Thing thing)
    {
        if (thing is not Corpse { InnerPawn: { } pawn })
        {
            return "";
        }

        var hediffs = pawn.health.hediffSet.hediffs.Select(hediff =>
            hediff.sourceDef != null
                ? $"{hediff.def.defName} from {hediff.sourceDef.defName}"
                : hediff.def.defName
        );
        return $" (corpse of {pawn.LabelShort}, {pawn.kindDef.defName}, "
            + $"{(spawned.Contains(pawn) ? "a scene colonist" : "not spawned by the scene")}, "
            + $"faction {pawn.Faction?.Name ?? "none"}, hediffs: {string.Join("; ", hediffs)})";
    }

    // Where WallOff puts the door in the ring around this stack.
    internal static IntVec3 DoorCellOf(Thing stack) =>
        GenAdj.CellsAdjacent8Way(stack).First(GenAdj.CellsAdjacentCardinal(stack).Contains);

    // Reachability searches out from a colonist's own cell whatever is on it, so a colonist on a
    // ring cell reaches both sides of the ring.
    private void MoveColonistsOutOfRing(Thing stack)
    {
        var ring = stack.OccupiedRect().ExpandedBy(1);
        foreach (
            var pawn in spawned
                .OfType<Pawn>()
                .Where(pawn =>
                    pawn.Map == Map
                    && (ring.Contains(pawn.Position) || ring.Contains(pawn.pather.nextCell))
                )
                .ToList()
        )
        {
            MoveColonist(
                pawn,
                GenRadial
                    .RadialCellsAround(stack.Position, RingClearanceRadius, useCenter: false)
                    .First(cell =>
                        !ring.Contains(cell)
                        && cell.Standable(Map)
                        && cell.GetFirstItem(Map) == null
                        && cell.GetFirstPawn(Map) == null
                    )
            );
        }
    }

    // Puts a colonist straight on this cell, ending what it was doing.
    internal void MoveColonist(Pawn pawn, IntVec3 cell)
    {
        pawn.DeSpawn();
        _ = GenSpawn.Spawn(pawn, cell, Map);
    }

    internal int CountOnMap(ThingDef def) =>
        Map.listerThings.ThingsOfDef(def).Sum(t => t.stackCount);

    internal int HeldByTrader(ThingDef def) =>
        TradeShip.Goods.Where(t => t.def == def).Sum(t => t.stackCount);

    internal static Quest? FindTradeQuest() =>
        Find.QuestManager.QuestsListForReading.FirstOrDefault(q =>
            q.root == QuestScriptDefOf.ROT_TradeShipTransportShip
        );

    // Opens comms through the real trade dialog, sells goods and accepts, then lets time pass
    // until the quest finishes. Everything after accepting follows from the colonists doing their
    // work. Sets CurrentSale; check it with ExpectSaleCompleted.
    internal IEnumerator SellAndWaitForCompletion(ThingDef def, int count, int haulHelpers = 0)
    {
        yield return SellAndWaitForLanding(def, count, haulHelpers);
        if (CurrentSale?.Quest != null)
        {
            yield return WaitForQuestToEnd();
        }
    }

    // Sells as SellAndWaitForCompletion does, but stops once every shuttle for the trader has
    // landed, so a test can interfere with the trade while it is under way. Hires this many haul
    // helpers with the sale, paid for out of it. With tickSingly, it stops on the tick the last
    // shuttle lands.
    internal IEnumerator SellAndWaitForLanding(
        ThingDef def,
        int count,
        int haulHelpers = 0,
        bool tickSingly = false
    )
    {
        var sale = new Sale(def, count, HeldByTrader(def), CountOnMap(def), CountOnMap(SilverDef));
        CurrentSale = sale;

        sale.SilverOwed = OpenCommsAndSell(def, count, haulHelpers);
        if (sale.SilverOwed <= 0)
        {
            yield break;
        }

        yield return WaitForShuttleQuest(sale, tickSingly);
    }

    // Sells everything the colony has of this def, across however many rows it's offered in, and
    // stops once every shuttle for the trader has landed.
    internal IEnumerator SellEveryRowAndWaitForLanding(ThingDef def)
    {
        var count = CountOnMap(def);
        var sale = new Sale(def, count, HeldByTrader(def), count, CountOnMap(SilverDef));
        CurrentSale = sale;

        TradeShip.TryOpenComms(spawned.OfType<Pawn>().First());
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        TradeAgreement = TradeShipData.tradeAgreementForQuest;
        Expect.IsNotNull(dialog, "Comms didn't open the trade dialog");
        Expect.IsNotNull(TradeAgreement, "No trade agreement started");
        if (dialog == null || TradeAgreement == null)
        {
            yield break;
        }

        var rows = TradeSession
            .deal.AllTradeables.Where(t =>
                t.ThingDef == def && t.CountHeldBy(Transactor.Colony) > 0
            )
            .ToList();
        foreach (var row in rows.Skip(1))
        {
            row.ForceTo(-row.CountHeldBy(Transactor.Colony));
        }
        sale.SilverOwed = TradeInOpenDialog(
            dialog,
            rows[0],
            -rows[0].CountHeldBy(Transactor.Colony)
        );
        Expect.GreaterThan(sale.SilverOwed, 0, "The sale doesn't pay any silver");
        if (sale.SilverOwed <= 0)
        {
            yield break;
        }

        yield return WaitForShuttleQuest(sale);
    }

    // Sells as SellAndWaitForLanding does, but ticks one tick at a time from accepting the deal and
    // stops as soon as the condition holds, so a test can act on the exact tick a shuttle changes
    // what it is doing.
    internal IEnumerator SellAndTickSinglyUntil(ThingDef def, int count, Func<bool> condition)
    {
        var sale = new Sale(def, count, HeldByTrader(def), CountOnMap(def), CountOnMap(SilverDef));
        CurrentSale = sale;

        sale.SilverOwed = OpenCommsAndSell(def, count);
        if (sale.SilverOwed > 0 && RecordShuttleQuest(sale))
        {
            yield return TickSinglyUntil(condition);
            Expect.IsTrue(condition(), "The trade never reached the state this test acts on");
        }
    }

    // Sells as SellAndWaitForLanding does, but lets the trade action make the sale, for a sale that
    // doesn't go through the scene's trade dialog. A purchase is a sale of a negative count. The
    // payment is the silver the trader set aside for the colony less the silver the colony pays.
    internal IEnumerator TradeAndWaitForLanding(ThingDef def, int count, Action trade) =>
        TradeAndWaitForLanding(def, count, Run(trade));

    // Sells as TradeAndWaitForLanding does, for a trade that takes time to make, such as a
    // colonist's job.
    internal IEnumerator TradeAndWaitForLanding(ThingDef def, int count, IEnumerator trade)
    {
        var sale = new Sale(def, count, HeldByTrader(def), CountOnMap(def), CountOnMap(SilverDef));
        CurrentSale = sale;

        yield return trade;
        TradeAgreement = TradeShip.GetData().activeTradeAgreement;
        Expect.IsNotNull(TradeAgreement, "The trade didn't start a trade agreement");
        if (TradeAgreement == null)
        {
            yield break;
        }
        sale.SilverOwed =
            TradeAgreement.thingsSoldToPlayer.Where(t => t.def == SilverDef).Sum(t => t.stackCount)
            - TradeAgreement
                .thingsSoldToTrader.Where(t => t.thing.def == SilverDef)
                .Sum(t => t.Count);

        yield return WaitForShuttleQuest(sale);
    }

    // Records the shuttle quest accepting the trade generated, then ticks until every shuttle for
    // the trader has landed. Quests of earlier sales in the scene that have ended are skipped.
    private IEnumerator WaitForShuttleQuest(Sale sale, bool tickSingly = false)
    {
        if (!RecordShuttleQuest(sale))
        {
            yield break;
        }

        yield return tickSingly
            ? TickSinglyUntil(() => AllToTraderShuttlesHaveLanded)
            : TickUntil(() => AllToTraderShuttlesHaveLanded);
        Expect.IsTrue(AllToTraderShuttlesHaveLanded, "Trade shuttles never all landed");
    }

    private bool RecordShuttleQuest(Sale sale)
    {
        var quest = Find.QuestManager.QuestsListForReading.FirstOrDefault(q =>
            q.root == QuestScriptDefOf.ROT_TradeShipTransportShip && !q.Historical
        );
        Expect.IsNotNull(quest, "Accepting the trade didn't generate the shuttle quest");
        Expect.IsNotNull(TradeAgreement!.tradeDeliveryMethod, "No delivery arranged for payment");
        if (quest == null)
        {
            return false;
        }
        sale.Quest = quest;
        sale.Shuttles = [.. ToTraderShuttles];
        sale.ShuttleCount = sale.Shuttles.Count;
        return true;
    }

    // Opens comms through the real trade dialog, buys goods from the trader paying with the
    // colony's silver and accepts, then lets time pass until the trader's shuttles have landed. A
    // purchase is recorded as a sale of a negative count, paid a negative amount of silver, so
    // ExpectSaleCompleted checks it the same way.
    internal IEnumerator BuyAndWaitForLanding(ThingDef def, int count)
    {
        var sale = new Sale(def, -count, HeldByTrader(def), CountOnMap(def), CountOnMap(SilverDef));
        CurrentSale = sale;

        var negotiator = spawned.OfType<Pawn>().First();
        TradeShip.TryOpenComms(negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        TradeAgreement = TradeShipData.tradeAgreementForQuest;
        Expect.IsNotNull(dialog, "Comms didn't open the trade dialog");
        Expect.IsNotNull(TradeAgreement, "No trade agreement started");
        if (dialog == null || TradeAgreement == null)
        {
            yield break;
        }
        var tradeable = TradeSession.deal.AllTradeables.FirstOrDefault(t =>
            t.ThingDef == def && t.CountHeldBy(Transactor.Trader) > 0
        );
        Expect.IsNotNull(tradeable, $"The trader doesn't offer {def.label}");
        if (tradeable == null)
        {
            dialog.Close(doCloseSound: false);
            yield break;
        }
        sale.SilverOwed = TradeInOpenDialog(dialog, tradeable, count);
        Expect.LessThan(sale.SilverOwed, 0, "The purchase doesn't cost any silver");
        if (sale.SilverOwed >= 0)
        {
            yield break;
        }

        yield return WaitForShuttleQuest(sale);
    }

    // Ticks until the current sale's quest is no longer ongoing.
    internal IEnumerator WaitForQuestToEnd() => WaitForQuestToEnd(() => { });

    // Ticks until the current sale's quest is no longer ongoing, calling eachFrame between batches
    // of ticks so a test can watch the trade unfold.
    internal IEnumerator WaitForQuestToEnd(Action eachFrame)
    {
        var quest = CurrentSale!.Quest!;
        yield return TickUntil(() =>
        {
            eachFrame();
            return quest.State != QuestState.Ongoing;
        });
    }

    // How many of the trader's shuttles delivering bought goods are on the map right now.
    internal int DeliveryShuttlesOnMap =>
        Map.listerThings.AllThings.Count(thing =>
            thing.TryGetComp<CompTradeShuttle>() is { isToTrader: false }
        );

    // How many shuttles the current sale's quest has sent to deliver bought goods.
    internal int DeliveryShuttlesSent =>
        CurrentSale!
            .Quest!.PartsListForReading.OfType<Quests.QuestPart_DeliverBoughtItemsByShuttles>()
            .Sum(part => part.shuttlesSent);

    // Ticks until the trader's shuttles have all left the map.
    internal IEnumerator WaitForShuttlesToLeave()
    {
        var shuttles = CurrentSale!.Shuttles;
        yield return TickUntil(() => shuttles.All(ship => !ship.shipThing.Spawned));
    }

    // Ticks one tick at a time until some, but not all, of the sold goods are aboard the shuttles,
    // so a test can act on a half-loaded shuttle.
    internal IEnumerator WaitForPartialLoad()
    {
        var sale = CurrentSale!;
        yield return TickSinglyUntil(() => LoadedInShuttles(sale.Def) != 0);
        var loaded = LoadedInShuttles(sale.Def);
        Expect.GreaterThan(loaded, 0, "Nothing was ever loaded onto the shuttle");
        Expect.LessThan(
            loaded,
            sale.Count,
            "The shuttle was fully loaded before it could be cancelled"
        );
    }

    // Sells as SellAndWaitForCompletion does, adding the def of every job other than this mod's
    // own loading job that a colonist runs on one of the sale's shuttles to otherJobsSeen.
    internal IEnumerator SellAndWatchShuttleJobs(
        ThingDef def,
        int count,
        HashSet<JobDef> otherJobsSeen
    )
    {
        yield return SellAndWaitForLanding(def, count);
        var sale = CurrentSale;
        if (sale?.Quest == null)
        {
            yield break;
        }
        var shuttles = sale.Shuttles.Select(ship => ship.shipThing).ToList();
        yield return WaitForQuestToEnd(() =>
        {
            foreach (var pawn in spawned.OfType<Pawn>())
            {
                var job = pawn.CurJob;
                if (
                    job != null
                    && job.def != JobDefOf.ROT_HaulMultipleToTransporter
                    && shuttles.Any(shuttle =>
                        job.targetA.Thing == shuttle
                        || job.targetB.Thing == shuttle
                        || job.targetC.Thing == shuttle
                    )
                )
                {
                    _ = otherJobsSeen.Add(job.def);
                }
            }
        });
    }

    // Ticks one tick at a time until one of the scene's colonists meets the condition, and returns
    // it through the callback, so a test can act on a hauler mid-trip.
    internal IEnumerator WaitForColonist(Func<Pawn, bool> condition, Action<Pawn?> found)
    {
        Pawn? match()
        {
            return spawned.OfType<Pawn>().FirstOrDefault(condition);
        }
        yield return TickSinglyUntil(() => match() != null);
        found(match());
    }

    // How much of this def lying on the map the trade protects from other colony jobs.
    internal int ProtectedOnMap(ThingDef def) =>
        Map.listerThings.ThingsOfDef(def).Sum(t => TradeAgreement!.ReservedCountFor(t));

    internal int LoadedInShuttles(ThingDef def) =>
        CurrentSale!
            .Shuttles.SelectMany(ship => ship.TransporterComp.innerContainer)
            .Where(t => t.def == def)
            .Sum(t => t.stackCount);

    // Does what the player's "renegotiate" button on a landed shuttle does, then changes the amount
    // sold to this many and accepts. The sale then expects the new amount and payment.
    internal void RenegotiateSale(int newCount)
    {
        var sale = CurrentSale!;
        var agreement = TradeAgreement!;
        Utils.BeginRenegotiation(agreement);
        agreement.tradeShip.TryOpenComms(agreement.negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Renegotiating didn't reopen the trade dialog");
        if (dialog == null)
        {
            Utils.EndRenegotiation();
            return;
        }

        var silverOwed = SellInOpenDialog(dialog, sale.Def, newCount);
        if (silverOwed > 0)
        {
            sale.Count = newCount;
            sale.SilverOwed = silverOwed;
        }
        else
        {
            dialog.Close(doCloseSound: false);
        }
    }

    // Renegotiates the row holding this thing down to this many sold, leaving every other row of
    // the deal as agreed.
    internal void RenegotiateRowOf(Thing rowThing, int newCount)
    {
        var sale = CurrentSale!;
        var agreement = TradeAgreement!;
        Utils.BeginRenegotiation(agreement);
        agreement.tradeShip.TryOpenComms(agreement.negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "Renegotiating didn't reopen the trade dialog");
        if (dialog == null)
        {
            Utils.EndRenegotiation();
            return;
        }

        var row = TradeSession.deal.AllTradeables.FirstOrDefault(t =>
            t.thingsColony.Contains(rowThing)
        );
        Expect.IsNotNull(row, $"{rowThing.LabelCap} isn't on any row of the renegotiation");
        if (row == null)
        {
            dialog.Close(doCloseSound: false);
            return;
        }

        var soldBefore = -row.CountToTransfer;
        sale.SilverOwed = TradeInOpenDialog(dialog, row, -newCount);
        sale.Count += newCount - soldBefore;
    }

    // Makes the trader leave this many ticks from now, so the shuttles' departure timer, which
    // follows it, runs out within the test. Call before selling.
    internal void ShortenTraderStay(int ticks) =>
        TradeShip.ticksUntilDeparture = ticks + Constants.AdditionalTicksAfterDeparture;

    // Lets the shuttles' departure timer run down to a minute from now, so it runs out while the
    // shuttles are partly loaded.
    internal void RunDownDepartureTimer()
    {
        var delay = CurrentSale!
            .Quest!.PartsListForReading.OfType<Quests.QuestPart_TradeShuttleLeaveDelay>()
            .First();
        delay.delayTicks -= delay.TicksLeft - 60;
    }

    // Turns hauling off for the colonists and ends whatever they are doing, so nothing more gets
    // loaded. Call before selling for a shuttle that stays empty.
    internal void StopColonistsHauling()
    {
        foreach (var pawn in spawned.OfType<Pawn>())
        {
            pawn.workSettings.SetPriority(WorkTypeDefOf.Hauling, 0);
            if (pawn.Spawned && pawn.CurJob != null)
            {
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced);
            }
        }
    }

    // Turns hauling back on after StopColonistsHauling.
    internal void ResumeColonistsHauling()
    {
        foreach (var pawn in spawned.OfType<Pawn>())
        {
            pawn.workSettings.SetPriority(WorkTypeDefOf.Hauling, 1);
        }
    }

    // Ticks until the shuttles' departure timer has run out and the trader is asking the player to
    // renegotiate down to what is loaded.
    internal IEnumerator WaitForDepartureRenegotiation()
    {
        yield return TickUntil(() => FindDepartureExplanation() != null);
        Expect.IsNotNull(
            FindDepartureExplanation(),
            "The expired departure timer didn't offer to renegotiate"
        );
    }

    // Does what the player does after the departure explanation: reopens comms with the deal cut
    // down to what is loaded, and accepts. The sale then expects only what was loaded. What a test
    // does with the open deal before accepting must leave the deal as it was.
    internal void AcceptDepartureRenegotiation(Action<TradeDeal>? beforeAccepting = null)
    {
        var sale = CurrentSale!;
        var explanation = FindDepartureExplanation();
        if (explanation == null)
        {
            return;
        }
        var loaded = LoadedInShuttles(sale.Def);
        _ = Find.WindowStack.TryRemove(explanation, doCloseSound: false);
        TradeShip.TryOpenComms(TradeAgreement!.negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        Expect.IsNotNull(dialog, "The departure renegotiation didn't reopen the trade dialog");
        if (dialog == null)
        {
            return;
        }

        var deal = TradeSession.deal;
        beforeAccepting?.Invoke(deal);
        deal.UpdateCurrencyCount();
        var silverOwed = deal.CurrencyTradeable.CountToTransfer;
        Expect.IsTrue(deal.TryExecute(out _), "The departure renegotiation was rejected");
        dialog.Close(doCloseSound: false);
        sale.Count = loaded;
        sale.SilverOwed = silverOwed;
    }

    // Matched by title, since other message boxes, such as vanilla's first-trade tutorial, can be
    // open too.
    internal static Dialog_MessageBox? FindDepartureExplanation()
    {
        string title = "RealisticOrbitalTrade.DepartureRenegotiationExplanationTitle".Translate();
        return Find
            .WindowStack.Windows.OfType<Dialog_MessageBox>()
            .FirstOrDefault(box => box.title == title);
    }

    // Does what the player's "cancel trade" button on a landed shuttle does.
    internal void CancelTradeFromShuttle()
    {
        var shuttle = CurrentSale!.Shuttles.First().shipThing;
        var cancel = shuttle.TryGetComp<CompTradeShuttle>()?.cancelTradeAction;
        Expect.IsNotNull(cancel, "The landed shuttle offers no way to cancel the trade");
        cancel?.Invoke();
    }

    // The assertions every completed sale shares: the quest succeeded, the goods left the colony
    // for the trader, and the payment arrived.
    internal void ExpectSaleCompleted()
    {
        var sale = CurrentSale!;
        Expect.AreEqual(QuestState.EndedSuccess, sale.Quest?.State, "Trade quest didn't succeed");
        Expect.IsNull(
            TradeShip.GetData().activeTradeAgreement,
            "Trade agreement is still active after delivery"
        );
        Expect.AreEqual(
            sale.TraderCountBefore + sale.Count,
            HeldByTrader(sale.Def),
            "Trader didn't receive the sold goods"
        );
        Expect.AreEqual(
            sale.MapCountBefore - sale.Count,
            CountOnMap(sale.Def),
            "Sold goods are still in the colony"
        );
        Expect.AreEqual(
            sale.SilverOnMapBefore + sale.SilverOwed,
            CountOnMap(SilverDef),
            "Payment didn't arrive"
        );
    }

    // The assertions every cancelled sale shares: the quest failed, nothing changed hands, and
    // the shuttles left.
    internal void ExpectSaleCancelled()
    {
        var sale = CurrentSale!;
        Expect.AreEqual(QuestState.EndedFailed, sale.Quest?.State, "Trade quest didn't fail");
        Expect.IsNull(
            TradeShip.GetData().activeTradeAgreement,
            "Trade agreement is still active after cancelling"
        );
        Expect.IsTrue(
            sale.Shuttles.All(ship => !ship.shipThing.Spawned),
            "A trade shuttle didn't leave"
        );
        Expect.AreEqual(
            sale.TraderCountBefore,
            HeldByTrader(sale.Def),
            "Trader kept goods from a cancelled trade"
        );
        Expect.AreEqual(
            sale.MapCountBefore,
            CountOnMap(sale.Def),
            "Goods from a cancelled trade weren't returned to the colony"
        );
        Expect.AreEqual(
            sale.SilverOnMapBefore,
            CountOnMap(SilverDef),
            "Silver arrived for a cancelled trade"
        );
    }

    // Lets this many ticks pass.
    internal IEnumerator TickFor(int ticks)
    {
        var until = ticked + ticks;
        yield return TickUntil(() => ticked >= until);
    }

    private static IEnumerator Run(Action action)
    {
        action();
        yield break;
    }

    // Queued incidents fire even with the storyteller off, and the game queues a stranger joining
    // the colony when its last able colonist dies or is downed.
    private static void DoTick()
    {
        Find.Storyteller.incidentQueue.Clear();
        Find.TickManager.DoSingleTick();
    }

    // Ticks the game a frame's worth at a time until the condition holds or the trade times out.
    internal IEnumerator TickUntil(Func<bool> condition)
    {
        while (!condition() && ticked < TradeTimeoutTicks)
        {
            for (var i = 0; i < TicksPerFrame; i++)
            {
                DoTick();
            }
            ticked += TicksPerFrame;
            yield return NextFrame();
        }
    }

    // Ticks the game one tick at a time until the condition holds or the trade times out.
    internal IEnumerator TickSinglyUntil(Func<bool> condition)
    {
        while (!condition() && ticked < TradeTimeoutTicks)
        {
            DoTick();
            ticked++;
            if (ticked % TicksPerFrame == 0)
            {
                yield return NextFrame();
            }
        }
    }

    // Returns the silver the colony is owed, or 0 after recording why the trade couldn't be made.
    private int OpenCommsAndSell(ThingDef def, int count, int haulHelpers = 0)
    {
        var negotiator = spawned.OfType<Pawn>().First();
        TradeShip.TryOpenComms(negotiator);
        var dialog = Find.WindowStack.WindowOfType<Dialog_Trade>();
        TradeAgreement = TradeShipData.tradeAgreementForQuest;
        Expect.IsNotNull(dialog, "Comms didn't open the trade dialog");
        Expect.IsNotNull(TradeAgreement, "No trade agreement started");
        return dialog == null || TradeAgreement == null
            ? 0
            : SellInOpenDialog(dialog, def, count, haulHelpers);
    }

    // Sets the open dialog's deal to sell exactly this many and accepts it. Returns the silver the
    // colony is owed, or 0 after recording why the deal wasn't made.
    private static int SellInOpenDialog(
        Dialog_Trade dialog,
        ThingDef def,
        int count,
        int haulHelpers = 0
    )
    {
        var deal = TradeSession.deal;
        if (haulHelpers > 0)
        {
            var helperRow = deal.AllTradeables.OfType<Tradeable_HaulHelpers>().FirstOrDefault();
            Expect.IsNotNull(helperRow, "The trade dialog doesn't offer haul helpers");
            helperRow?.ForceTo(haulHelpers);
        }
        var tradeable = deal.AllTradeables.FirstOrDefault(t =>
            t.ThingDef == def && t.CountHeldBy(Transactor.Colony) > 0
        );
        Expect.IsNotNull(tradeable, $"Colony {def.label} isn't offered for sale");
        if (tradeable == null)
        {
            return 0;
        }
        var silverToReceive = TradeInOpenDialog(dialog, tradeable, -count);
        Expect.GreaterThan(silverToReceive, 0, "The sale doesn't pay any silver");
        return silverToReceive;
    }

    // Sets the open dialog's deal to transfer this many of the tradeable (negative to sell,
    // positive to buy) and accepts it. Returns the silver the colony receives, negative when it
    // pays.
    private static int TradeInOpenDialog(Dialog_Trade dialog, Tradeable tradeable, int count)
    {
        var deal = TradeSession.deal;
        tradeable.ForceTo(count);
        deal.UpdateCurrencyCount();
        var silverToReceive = deal.CurrencyTradeable.CountToTransfer;

        Expect.IsTrue(deal.TryExecute(out var actuallyTraded), "Trade was rejected");
        Expect.IsTrue(actuallyTraded, "Trade didn't execute");
        dialog.Close(doCloseSound: false);
        // Other mods close the session once a trade is made so the rest of the trade must not
        // depend on it.
        TradeSession.Close();
        return silverToReceive;
    }

    // The alerts readout only drops a quest part's alert while it can still find the quest in the
    // quest manager, so removing the quest first would leave the alert on screen for good.
    private static void RemoveQuestAlerts(Quest quest)
    {
        if (
            Find.UIRoot is not UIRoot_Play root
            || AccessTools.Field(typeof(AlertsReadout), "activeAlerts").GetValue(root.alerts)
                is not List<Alert> activeAlerts
        )
        {
            return;
        }

        foreach (var part in quest.PartsListForReading.OfType<QuestPartActivable>())
        {
            if (part.CachedAlert is { } alert)
            {
                _ = activeAlerts.Remove(alert);
            }
        }
    }

    private static void EndTradeQuestsAndAgreements()
    {
        foreach (var quest in Find.QuestManager.QuestsListForReading.ToList())
        {
            if (
                quest.root != QuestScriptDefOf.ROT_TradeShipTransportShip
                && quest.root != QuestScriptDefOf.ROT_TradeShipMakeAmends
            )
            {
                continue;
            }
            if (quest.State == QuestState.Ongoing)
            {
                quest.End(QuestEndOutcome.Unknown, sendLetter: false);
            }
            RemoveQuestAlerts(quest);
            Find.QuestManager.Remove(quest);
        }
        // Ending a quest early skips the part that ends its trade agreement.
        var gameComponent = RealisticOrbitalTradeGameComponent.Current;
        foreach (var agreement in gameComponent.ActiveTradeAgreements.ToList())
        {
            gameComponent.EndTradeAgreement(agreement);
        }
    }

    public void Dispose()
    {
        DebugSettings.enableStoryteller = storytellerWasEnabled;
        DebugSettings.enableRandomMentalStates = randomMentalStatesWereEnabled;
        if (!sceneRandSetAside)
        {
            Rand.StateCompressed = randStateOutsideScene;
        }
        previousSettings.Apply();
        if (landingSpotsPatched)
        {
            landingSpotHarmony.UnpatchAll(LandingSpotHarmonyId);
            reservedLandingSpots.Clear();
        }
        shuttleTransporter.massCapacity = previousShuttleCapacity;
        Find.TickManager.CurTimeSpeed = previousTimeSpeed;
        // The ticks a scene runs count towards the next autosave, which would otherwise be due as
        // soon as the normal interval is back and land in the next test.
        Find.Autosaver.ticksSinceSave = 0;
        Prefs.AutosaveIntervalDays = previousAutosaveIntervalDays;
        TradeShipData.tradeAgreementForQuest = null;
        Utils.EndRenegotiation();

        List<TradeAgreement> agreements =
        [
            .. new[] { TradeAgreement }
                .Concat(otherTraders.Select(trader => trader.GetData().activeTradeAgreement))
                .OfType<TradeAgreement>(),
        ];
        foreach (var trader in otherTraders.Prepend(TradeShip))
        {
            if (!trader.Departed)
            {
                trader.Depart();
            }
        }
        EndTradeQuestsAndAgreements();
        foreach (var letter in Find.LetterStack.LettersListForReading.ToList())
        {
            if (!lettersBefore.Contains(letter))
            {
                Find.LetterStack.RemoveLetter(letter);
            }
        }
        // Nothing destroyed from here on is a loss to a trade that no longer exists.
        foreach (var agreement in agreements)
        {
            agreement.toTraderTransportShip = null;
            agreement.additionalToTraderTransportShips.Clear();
        }
        foreach (
            var ship in Find
                .TransportShipManager.AllTransportShips.Where(ship => !shipsBefore.Contains(ship))
                .ToList()
        )
        {
            if (!ship.Disposed)
            {
                ship.Dispose();
            }
        }
        foreach (var cell in homeCellsAdded)
        {
            Map.areaManager.Home[cell] = false;
        }
        foreach (var thing in spawned.Concat(spawnedAnimals).Concat(HaulHelpersOnMap))
        {
            if (!thing.Destroyed)
            {
                thing.Destroy();
            }
        }
        DestroySpawnedHaulHelpers();
        previousHaulHelperState.Apply();
        PocketMapUtility.DestroyPocketMap(otherMap);
        RemoveOtherColony();
        // Removing the colonists can queue an incident too.
        Find.Storyteller.incidentQueue.Clear();
        // Destroying a shuttle or a pawn drops whatever it holds onto the map, so sweep until
        // nothing is left.
        var shuttleDef = TransportShipDefOf.Ship_Shuttle.shipThing;
        for (var pass = 0; pass < 5; pass++)
        {
            var leftovers = Map
                .listerThings.AllThings.Where(thing =>
                    !thing.Destroyed
                    && (
                        thing.def.category == ThingCategory.Item
                        || thing.def == shuttleDef
                        || thing.TryGetComp<CompTradeShuttle>() != null
                    )
                )
                .ToList();
            if (leftovers.Count == 0)
            {
                break;
            }
            foreach (var thing in leftovers)
            {
                if (!thing.Destroyed)
                {
                    thing.Destroy();
                }
            }
        }
        Expect.IsFalse(
            Map.listerThings.AllThings.Any(thing =>
                !thing.Destroyed
                && (
                    thing.def.category == ThingCategory.Item
                    || thing.def == shuttleDef
                    || thing.TryGetComp<CompTradeShuttle>() != null
                )
            ),
            "Could not clean leftover items from the map"
        );
        // Closes every message box the test or the cleanup above opened.
        foreach (var box in Find.WindowStack.Windows.OfType<Dialog_MessageBox>().ToList())
        {
            _ = Find.WindowStack.TryRemove(box, doCloseSound: false);
        }
    }

    // What a sale started with, and what it was agreed to be worth.
    internal sealed class Sale(
        ThingDef def,
        int count,
        int traderCountBefore,
        int mapCountBefore,
        int silverOnMapBefore
    )
    {
        internal ThingDef Def { get; } = def;
        internal int Count { get; set; } = count;
        internal int TraderCountBefore { get; } = traderCountBefore;
        internal int MapCountBefore { get; } = mapCountBefore;
        internal int SilverOnMapBefore { get; } = silverOnMapBefore;
        internal int SilverOwed { get; set; }
        internal int ShuttleCount { get; set; }
        internal Quest? Quest { get; set; }
        internal List<TransportShip> Shuttles { get; set; } = [];
    }

    // The orbital traders' standing towards the colony and its haul helper state.
    internal readonly record struct HaulHelperState(
        Standing Standing,
        bool HaulHelpersBanned,
        bool BlacklistedForShuttle,
        bool BlacklistedForHaulHelper,
        bool ArrestWarningConfirmed,
        List<Pawn> ArrestedHaulHelpers,
        List<HaulHelpers.LostHaulHelper> LostHaulHelpers
    )
    {
        internal static HaulHelperState Capture()
        {
            var gameComponent = RealisticOrbitalTradeGameComponent.Current;
            return new(
                gameComponent.Standing,
                gameComponent.HaulHelpersBanned,
                gameComponent.BlacklistedForShuttle,
                gameComponent.BlacklistedForHaulHelper,
                gameComponent.HaulHelperArrestWarningConfirmed,
                [.. gameComponent.ArrestedHaulHelpers],
                [.. gameComponent.LostHaulHelpers]
            );
        }

        internal void Apply()
        {
            var gameComponent = RealisticOrbitalTradeGameComponent.Current;
            gameComponent.Standing = Standing;
            gameComponent.HaulHelpersBanned = HaulHelpersBanned;
            gameComponent.BlacklistedForShuttle = BlacklistedForShuttle;
            gameComponent.BlacklistedForHaulHelper = BlacklistedForHaulHelper;
            gameComponent.HaulHelperArrestWarningConfirmed = ArrestWarningConfirmed;
            gameComponent.ArrestedHaulHelpers.Clear();
            gameComponent.ArrestedHaulHelpers.AddRange(ArrestedHaulHelpers);
            gameComponent.LostHaulHelpers.Clear();
            gameComponent.LostHaulHelpers.AddRange(LostHaulHelpers);
        }
    }

    // Every mod setting, so a test runs on known values instead of whatever the player has saved
    // in the mod's config file, and the player's values come back afterwards.
    internal readonly record struct SettingsSnapshot(
        bool PrintDevMessages,
        bool RenegotiationWarningShown,
        bool ActiveTradePausesDepartureTimer,
        int MinTicksUntilDepartureBeforeGraceTime,
        int DepartureGraceTimeTicks,
        int MinimumTradeThreshold,
        bool UseMinimumTradeThreshold,
        int MinimumTradeDeviation,
        bool DeliverItemsViaDropPod,
        int BuyMoreTimeTicksPerPurchase,
        int BuyMoreTimeBaseSilverCost,
        float BuyMoreTimeCostGrowthFactor,
        int HitPointsTolerancePercent
    )
    {
        // The mod's own defaults.
        internal static SettingsSnapshot Defaults { get; } =
            new(
                PrintDevMessages: false,
                RenegotiationWarningShown: false,
                ActiveTradePausesDepartureTimer: false,
                MinTicksUntilDepartureBeforeGraceTime: 20000,
                DepartureGraceTimeTicks: 40000,
                MinimumTradeThreshold: 600,
                UseMinimumTradeThreshold: false,
                MinimumTradeDeviation: 15,
                DeliverItemsViaDropPod: false,
                BuyMoreTimeTicksPerPurchase: 7500,
                BuyMoreTimeBaseSilverCost: 200,
                BuyMoreTimeCostGrowthFactor: 1.5f,
                HitPointsTolerancePercent: 2
            );

        internal static SettingsSnapshot Capture() =>
            new(
                Settings._printDevMessages,
                Settings._renegotiationWarningShown,
                Settings._activeTradePausesDepartureTimer,
                Settings._minTicksUntilDepartureBeforeGraceTime,
                Settings._departureGraceTimeTicks,
                Settings._minimumTradeThreshold.Value,
                Settings._useMinimumTradeThreshold,
                Settings._minimumTradeDeviation,
                Settings._deliverItemsViaDropPod,
                Settings._buyMoreTimeTicksPerPurchase,
                Settings._buyMoreTimeBaseSilverCost.Value,
                Settings._buyMoreTimeCostGrowthFactor,
                Settings._hitPointsTolerancePercent
            );

        internal void Apply()
        {
            Settings._printDevMessages = PrintDevMessages;
            Settings._renegotiationWarningShown = RenegotiationWarningShown;
            Settings._activeTradePausesDepartureTimer = ActiveTradePausesDepartureTimer;
            Settings._minTicksUntilDepartureBeforeGraceTime = MinTicksUntilDepartureBeforeGraceTime;
            Settings._departureGraceTimeTicks = DepartureGraceTimeTicks;
            Settings._minimumTradeThreshold.Value = MinimumTradeThreshold;
            Settings._useMinimumTradeThreshold = UseMinimumTradeThreshold;
            Settings._minimumTradeDeviation = MinimumTradeDeviation;
            Settings._deliverItemsViaDropPod = DeliverItemsViaDropPod;
            Settings._buyMoreTimeTicksPerPurchase = BuyMoreTimeTicksPerPurchase;
            Settings._buyMoreTimeBaseSilverCost.Value = BuyMoreTimeBaseSilverCost;
            Settings._buyMoreTimeCostGrowthFactor = BuyMoreTimeCostGrowthFactor;
            Settings._hitPointsTolerancePercent = HitPointsTolerancePercent;
        }
    }
}
#pragma warning restore CA1506
