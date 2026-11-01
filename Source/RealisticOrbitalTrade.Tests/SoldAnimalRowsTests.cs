using DevTools.Testing;
using RealisticOrbitalTrade.Core;

namespace RealisticOrbitalTrade.Tests;

// Sold non-humanlike pawns vanilla trades as one go on one row showing how many are sold, and the
// ones it keeps apart get a row each. Regression guard for sold rows merging as -1 however many
// animals they held, which understated the sale in renegotiation.
[TestFixture(TestType.Playing)]
internal sealed class SoldAnimalRowsTests
{
    private readonly List<Pawn> pawns = [];

    private static PawnKindDef Cow => PawnKindDef.Named("Cow");
    private static PawnKindDef Chicken => PawnKindDef.Named("Chicken");

    // TradeAgreement.MatchingTradeable dereferences TradeSession.trader - see FakeTrader.
    [SetUp]
    public static void SetUpTradeSession() => TradeSession.trader = new FakeTrader();

    [TearDown]
    public void TearDown()
    {
        TradeSession.trader = null;
        foreach (var pawn in pawns)
        {
            if (!pawn.Destroyed)
            {
                pawn.Destroy();
            }
        }
        pawns.Clear();
    }

    private Pawn NewAnimal(PawnKindDef? kind = null, Gender gender = Gender.Female, float age = 3f)
    {
        var pawn = TradeScene.GenerateAnimal(kind ?? Cow, gender, age);
        pawns.Add(pawn);
        return pawn;
    }

    private static TradeAgreement NewTradeAgreement(params Pawn[] sold)
    {
        var tradeAgreement = new TradeAgreement();
        tradeAgreement.thingsSoldToPlayer = new ThingOwner<Thing>(tradeAgreement);
        tradeAgreement.tradeDeliveryMethod = new TradeDeliveryMethod_DropPod(tradeAgreement);
        tradeAgreement.pawnsSoldToTrader.AddRange(sold);
        return tradeAgreement;
    }

    // A row vanilla's own scan of the colony's stock would have made.
    private static Tradeable_Pawn ScannedRow(params Pawn[] found)
    {
        Tradeable_Pawn row = new();
        foreach (var pawn in found)
        {
            row.AddThing(pawn, Transactor.Colony);
        }
        return row;
    }

    private static List<Tradeable> Rows(TradeAgreement agreement, params Tradeable[] scanned)
    {
        List<Tradeable> rows = [.. scanned];
        agreement.MergeAgreedTradeablesInto(rows);
        return rows;
    }

    private static void ExpectRows(List<Tradeable> rows, params int[] expected) =>
        Expect.AreEqual(
            string.Join(", ", expected.OrderBy(count => count)),
            string.Join(", ", rows.Select(row => row.CountToTransfer).OrderBy(count => count))
        );

    private static void ExpectSoldAsOneRow(Pawn first, Pawn second) =>
        ExpectRows(Rows(NewTradeAgreement(first, second)), -2);

    private static void ExpectSoldAsTwoRows(Pawn first, Pawn second) =>
        ExpectRows(Rows(NewTradeAgreement(first, second)), -1, -1);

    private static void AddHediff(Pawn pawn, string defName) =>
        pawn.health.AddHediff(DefDatabase<HediffDef>.GetNamed(defName));

    [Test]
    public void IdenticalAnimalsShareARowCountingEveryOne([Parameters(1, 2, 3, 5)] int count)
    {
        var sold = Enumerable.Range(0, count).Select(_ => NewAnimal()).ToArray();

        var rows = Rows(NewTradeAgreement(sold));

        ExpectRows(rows, -count);
        Expect.AreEqual(count, rows[0].CountHeldBy(Transactor.Colony));
        Expect.IsTrue(rows[0] is Tradeable_Pawn, "A sold animal's row isn't a pawn row");
    }

    [Test]
    public void AnimalsWithinAYearOfAgeShareARow() =>
        ExpectSoldAsOneRow(NewAnimal(age: 3f), NewAnimal(age: 3.9f));

    [Test]
    public void NumericallyNamedAndUnnamedAnimalsShareARow()
    {
        var numbered = NewAnimal();
        numbered.Name = new NameSingle("Cow 1", numerical: true);

        ExpectSoldAsOneRow(numbered, NewAnimal());
    }

    [Test]
    public void AnimalsWithTheSameSicknessShareARow()
    {
        var first = NewAnimal();
        var second = NewAnimal();
        AddHediff(first, "Flu");
        AddHediff(second, "Flu");

        ExpectSoldAsOneRow(first, second);
    }

    [Test]
    public void IdenticalMechanoidsShareARow()
    {
        var kind = PawnKindDef.Named("Mech_Scyther");

        ExpectSoldAsOneRow(NewAnimal(kind, Gender.None), NewAnimal(kind, Gender.None));
    }

    [Test]
    public void OtherKindsOfAnimalGetTheirOwnRow() =>
        ExpectSoldAsTwoRows(NewAnimal(Cow), NewAnimal(Chicken));

    [Test]
    public void OtherGendersGetTheirOwnRow() =>
        ExpectSoldAsTwoRows(NewAnimal(gender: Gender.Female), NewAnimal(gender: Gender.Male));

    [Test]
    public void OtherLifeStagesWithinAYearOfAgeGetTheirOwnRow()
    {
        var calf = NewAnimal(age: 0.1f);
        var adult = NewAnimal(age: 0.9f);
        Expect.AreNotEqual(
            calf.ageTracker.CurLifeStageIndex,
            adult.ageTracker.CurLifeStageIndex,
            "The calf and the adult are in the same life stage"
        );

        ExpectSoldAsTwoRows(calf, adult);
    }

    [Test]
    public void AnimalsOverAYearApartGetTheirOwnRow() =>
        ExpectSoldAsTwoRows(NewAnimal(age: 3f), NewAnimal(age: 4.5f));

    [Test]
    public void AProperlyNamedAnimalGetsItsOwnRow()
    {
        var named = NewAnimal();
        named.Name = new NameSingle("Bessie");

        ExpectSoldAsTwoRows(named, NewAnimal());
    }

    [Test]
    public void TwoProperlyNamedAnimalsGetARowEach()
    {
        var first = NewAnimal();
        var second = NewAnimal();
        first.Name = new NameSingle("Bessie");
        second.Name = new NameSingle("Daisy");

        ExpectSoldAsTwoRows(first, second);
    }

    [Test]
    public void ABondedAnimalGetsItsOwnRow()
    {
        var colonist = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
        pawns.Add(colonist);
        var bonded = NewAnimal();
        bonded.relations.AddDirectRelation(PawnRelationDefOf.Bond, colonist);

        ExpectSoldAsTwoRows(bonded, NewAnimal());
    }

    [Test]
    public void AnInjuredAnimalGetsItsOwnRow()
    {
        var injured = NewAnimal();
        var cut = HediffMaker.MakeHediff(HediffDefOf.Cut, injured, injured.RaceProps.body.corePart);
        cut.Severity = 1f;
        injured.health.AddHediff(cut);

        ExpectSoldAsTwoRows(injured, NewAnimal());
    }

    [Test]
    public void AVisiblyPregnantAnimalGetsItsOwnRow()
    {
        var pregnant = NewAnimal();
        _ = pregnant.health.AddHediff(HediffDefOf.Pregnant);
        Expect.IsTrue(
            pregnant.health.hediffSet.HasHediff(HediffDefOf.Pregnant, mustBeVisible: true),
            "The pregnancy isn't visible"
        );

        ExpectSoldAsTwoRows(pregnant, NewAnimal());
    }

    [Test]
    public void ASickAnimalGetsARowApartFromAHealthyOne()
    {
        var sick = NewAnimal();
        AddHediff(sick, "Flu");

        ExpectSoldAsTwoRows(sick, NewAnimal());
    }

    [Test]
    public void AnimalsWithDifferentSicknessesGetARowEach()
    {
        var first = NewAnimal();
        var second = NewAnimal();
        AddHediff(first, "Flu");
        AddHediff(second, "Plague");

        ExpectSoldAsTwoRows(first, second);
    }

    [Test]
    public void ColonistsNeverShareARow()
    {
        var first = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
        var second = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
        pawns.Add(first);
        pawns.Add(second);

        ExpectSoldAsTwoRows(first, second);
    }

    [Test]
    public void AMixOfGroupsCountsEachGroupOnItsOwnRow()
    {
        var named = NewAnimal();
        named.Name = new NameSingle("Bessie");

        var rows = Rows(
            NewTradeAgreement(
                NewAnimal(gender: Gender.Female),
                NewAnimal(Chicken),
                NewAnimal(gender: Gender.Male),
                named,
                NewAnimal(gender: Gender.Female),
                NewAnimal(gender: Gender.Male),
                NewAnimal(gender: Gender.Female)
            )
        );

        ExpectRows(rows, -3, -2, -1, -1);
    }

    [Test]
    public void UnsoldAnimalsOnTheSameRowArentCounted()
    {
        var unsold = NewAnimal();
        var first = NewAnimal();
        var second = NewAnimal();

        var rows = Rows(NewTradeAgreement(first, second), ScannedRow(unsold, first, second));

        ExpectRows(rows, -2);
        Expect.AreEqual(3, rows[0].CountHeldBy(Transactor.Colony));
    }

    [Test]
    public void SoldAnimalsTheScanDidntFindJoinTheRowItMade()
    {
        // E.g. one already aboard the shuttle, which is no longer colony stock.
        var boarded = NewAnimal();
        var waiting = NewAnimal();

        var rows = Rows(NewTradeAgreement(boarded, waiting), ScannedRow(waiting));

        ExpectRows(rows, -2);
        Expect.AreEqual(2, rows[0].CountHeldBy(Transactor.Colony));
    }

    [Test]
    public void TheScansRowIsntAddedToTwice()
    {
        var first = NewAnimal();
        var second = NewAnimal();

        var rows = Rows(NewTradeAgreement(first, second), ScannedRow(first, second));

        Expect.AreEqual(1, rows.Count);
        Expect.AreEqual(2, rows[0].thingsColony.Count);
    }

    [Test]
    public void ALostAnimalIsntCounted()
    {
        var lost = NewAnimal();
        var first = NewAnimal();
        var second = NewAnimal();
        lost.Destroy();

        ExpectRows(Rows(NewTradeAgreement(lost, first, second)), -2);
    }

    [Test]
    public void AnUnchangedRowIsNoRenegotiationChange()
    {
        var unsold = NewAnimal();
        var first = NewAnimal();
        var second = NewAnimal();
        var agreement = NewTradeAgreement(first, second);

        var changes = TradeAgreement.ComputeRenegotiationChanges(
            Rows(agreement),
            Rows(agreement, ScannedRow(unsold, first, second))
        );

        Expect.IsEmpty(changes);
    }

    [Test]
    public void SellingOneMoreFromARowIsARenegotiationChangeOfOne()
    {
        var unsold = NewAnimal();
        var first = NewAnimal();
        var second = NewAnimal();
        var agreement = NewTradeAgreement(first, second);
        var reopened = Rows(agreement, ScannedRow(unsold, first, second));
        reopened[0].ForceTo(-3);

        var changes = TradeAgreement.ComputeRenegotiationChanges(Rows(agreement), reopened);

        Expect.AreEqual(1, changes.Count);
        Expect.AreEqual(TradeAgreement.TransferDirection.ToTrader, changes[0].direction);
        Expect.AreEqual(1, changes[0].amount);
    }

    [Test]
    public static IEnumerator RenegotiatingShowsEverySoldAnimalAndWhatTheDealPays()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var cow = Cow;
        for (var i = 0; i < 4; i++)
        {
            _ = scene.SpawnAnimal(cow, Gender.Female);
        }
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(cow.race, 3);
        var (rows, silverOwed) = scene.DealInRenegotiation(cow.race);

        Expect.AreEqual(1, rows.Count, "The cows aren't on one row");
        Expect.AreEqual(-3, rows.FirstOrDefault(), "The row doesn't show every sold cow");
        Expect.AreEqual(scene.CurrentSale!.SilverOwed, silverOwed, "The deal's payment changed");
    }

    [Test]
    public static IEnumerator RenegotiatingToSellOneMoreSellsOnlyThatOne()
    {
        using var scene = new TradeScene(Find.CurrentMap);
        var cow = Cow;
        for (var i = 0; i < 4; i++)
        {
            _ = scene.SpawnAnimal(cow, Gender.Female);
        }
        scene.StopColonistsHauling();

        yield return scene.SellAndWaitForLanding(cow.race, 2);
        scene.RenegotiateSale(3);

        var sold = scene.TradeAgreement!.pawnsSoldToTrader;
        Expect.AreEqual(3, sold.Count, "Didn't end up with exactly the agreed cows sold");
        Expect.AreEqual(3, sold.Distinct().Count(), "A cow was sold twice");
    }
}
