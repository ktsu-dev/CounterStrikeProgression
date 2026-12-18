// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.CounterStrikeProgression.Test;

using ktsu.CounterStrikeProgression.Core;
using ktsu.CounterStrikeProgression.Core.Floaties;
using ktsu.CounterStrikeProgression.Core.Players;
using ktsu.CounterStrikeProgression.Core.Progression;
using ktsu.CounterStrikeProgression.Core.Recap;
using ktsu.CounterStrikeProgression.Core.Tracking;

[TestClass]
public sealed class BountyTests
{
	private const int Leader = 1;
	private const int Hunter = 2;
	private const int Victim = 9;
	private const ulong HumanId = 76561197960265729;

	private static BountyBoard Board(int startKills = 5, int xpPerKill = 50) =>
		new(new ProgressionSettings { BountyStartKills = startKills, BountyXpPerKill = xpPerKill });

	private static List<BountyChange> Streak(BountyBoard board, int slot, int kills)
	{
		List<BountyChange> changes = [];
		for (int i = 0; i < kills; i++)
		{
			changes.AddRange(board.Kill(slot, Victim, killerUntracked: false, teamkill: false, killerLoaded: true));
		}

		return changes;
	}

	[TestMethod]
	public void TheBountyIsPlacedOnceAStreakReachesTheStart()
	{
		BountyBoard board = Board();

		Assert.IsEmpty(Streak(board, Leader, 4));
		Assert.IsNull(board.HolderSlot);

		List<BountyChange> changes = Streak(board, Leader, 1);
		Assert.HasCount(1, changes);
		Assert.AreEqual(new BountyChange(BountyChangeKind.Placed, Leader, 5, 250), changes[0]);
		Assert.AreEqual(Leader, board.HolderSlot);
	}

	[TestMethod]
	public void TheBountyGrowsWithEachKillAndIsAnnouncedEveryStartKills()
	{
		BountyBoard board = Board();
		Streak(board, Leader, 5);

		Assert.IsEmpty(Streak(board, Leader, 4));
		Assert.AreEqual(450, board.Value(board.StreakOf(Leader)));

		List<BountyChange> changes = Streak(board, Leader, 1);
		Assert.HasCount(1, changes);
		Assert.AreEqual(new BountyChange(BountyChangeKind.Raised, Leader, 10, 500), changes[0]);
	}

	[TestMethod]
	public void EndingTheStreakPaysTheKiller()
	{
		BountyBoard board = Board();
		Streak(board, Leader, 7);

		IReadOnlyList<BountyChange> changes = board.Kill(Hunter, Leader, killerUntracked: false, teamkill: false, killerLoaded: true);

		Assert.HasCount(1, changes);
		Assert.AreEqual(new BountyChange(BountyChangeKind.Collected, Leader, 7, 350, Hunter), changes[0]);
		Assert.IsNull(board.HolderSlot);
		Assert.AreEqual(0, board.StreakOf(Leader));
		Assert.AreEqual(1, board.StreakOf(Hunter));
	}

	[TestMethod]
	public void AnUntrackedKillerLeavesTheBountyUnclaimed()
	{
		BountyBoard board = Board();
		Streak(board, Leader, 5);

		IReadOnlyList<BountyChange> changes = board.Kill(Hunter, Leader, killerUntracked: true, teamkill: false, killerLoaded: false);

		Assert.HasCount(1, changes);
		Assert.AreEqual(BountyChangeKind.Lost, changes[0].Kind);
		Assert.AreEqual(0, board.StreakOf(Hunter));
	}

	[TestMethod]
	public void ASuicideOrLeavingLosesTheBounty()
	{
		BountyBoard board = Board();
		Streak(board, Leader, 6);

		IReadOnlyList<BountyChange> changes = board.Drop(Leader);

		Assert.HasCount(1, changes);
		Assert.AreEqual(new BountyChange(BountyChangeKind.Lost, Leader, 6, 300), changes[0]);
		Assert.IsNull(board.HolderSlot);
	}

	[TestMethod]
	public void ALongerStreakTakesTheBounty()
	{
		BountyBoard board = Board();
		Streak(board, Leader, 5);
		Streak(board, Hunter, 5);
		Assert.AreEqual(Leader, board.HolderSlot);

		List<BountyChange> changes = Streak(board, Hunter, 1);

		Assert.HasCount(1, changes);
		Assert.AreEqual(new BountyChange(BountyChangeKind.Placed, Hunter, 6, 300), changes[0]);
		Assert.AreEqual(Hunter, board.HolderSlot);
	}

	[TestMethod]
	public void TheNextLongestStreakTakesTheBountyWhenTheHolderFalls()
	{
		BountyBoard board = Board();
		const int third = 3;
		Streak(board, Leader, 8);
		Streak(board, Hunter, 6);

		IReadOnlyList<BountyChange> changes = board.Kill(third, Leader, killerUntracked: false, teamkill: false, killerLoaded: true);

		Assert.HasCount(2, changes);
		Assert.AreEqual(BountyChangeKind.Collected, changes[0].Kind);
		Assert.AreEqual(third, changes[0].CollectorSlot);
		Assert.AreEqual(new BountyChange(BountyChangeKind.Placed, Hunter, 6, 300), changes[1]);
	}

	[TestMethod]
	public void TrackedBotCarriesAndLosesTheBounty()
	{
		BountyBoard board = Board();

		List<BountyChange> placed = Streak(board, Leader, 5);
		Assert.AreEqual(BountyChangeKind.Placed, placed.Single().Kind);
		Assert.AreEqual(Leader, placed.Single().HolderSlot);

		IReadOnlyList<BountyChange> changes = board.Kill(Hunter, Leader, killerUntracked: false, teamkill: false, killerLoaded: true);

		BountyChange collected = Assert.ContainsSingle(changes);
		Assert.AreEqual(BountyChangeKind.Collected, collected.Kind);
		Assert.AreEqual(Hunter, collected.CollectorSlot);
		Assert.AreEqual(board.Value(5), collected.Xp);
	}

	[TestMethod]
	public void UntrackedKillerNeitherScoresNorCollects()
	{
		BountyBoard board = Board();

		for (int i = 0; i < 10; i++)
		{
			Assert.IsEmpty(board.Kill(Leader, Victim, killerUntracked: true, teamkill: false, killerLoaded: false));
		}

		Assert.IsNull(board.HolderSlot);
	}

	[TestMethod]
	public void ClearingForgetsEveryStreak()
	{
		BountyBoard board = Board();
		Streak(board, Leader, 5);

		board.Clear();

		Assert.IsNull(board.HolderSlot);
		Assert.AreEqual(0, board.StreakOf(Leader));
	}

	[TestMethod]
	[DataRow(0, 50)]
	[DataRow(5, 0)]
	public void ZeroTurnsBountiesOff(int startKills, int xpPerKill)
	{
		BountyBoard board = Board(startKills, xpPerKill);

		Assert.IsFalse(board.Enabled);
		Assert.IsEmpty(Streak(board, Leader, 20));
		Assert.IsNull(board.HolderSlot);
	}

	[TestMethod]
	public void CollectingABountyPaysRankXpInFull()
	{
		ProgressionEngine engine = TestHelpers.Engine(s => s.BotXpMultiplier = 0.25);
		PlayerProgress player = TestHelpers.Player();

		ProgressionResult result = engine.ApplyBounty(player, "Leader", 7, 350);

		Assert.AreEqual(350, result.XpGained);
		Assert.AreEqual(350, player.RankXp);
		ProgressionNotice notice = result.Notices.Single(n => n.Kind == NoticeKind.BountyCollected);
		Assert.AreEqual("Leader", notice.PlayerName);
		Assert.AreEqual(7, notice.Value);
		Assert.AreEqual(350, notice.Xp);
		Assert.IsTrue(notice.Broadcast);
	}

	[TestMethod]
	public void ABountyShowsOnTheFloatieAndTheRecap()
	{
		ProgressionEngine engine = TestHelpers.Engine();
		ProgressionResult result = engine.ApplyBounty(TestHelpers.Player(), "Leader", 5, 250);

		Assert.Contains("Bounty", FloatieMerger.Labels(result));
		Assert.AreEqual("Leader's bounty", RecapTracker.Describe(result.Notices.Single(n => n.Kind == NoticeKind.BountyCollected)));
	}

	[TestMethod]
	public void EachChangeHasAChatLine()
	{
		Assert.AreEqual("Ann leads with a 5-kill streak. End it for a 250 XP bounty!", BountyBoard.Describe(new(BountyChangeKind.Placed, Leader, 5, 250), "Ann"));
		Assert.AreEqual("Ann is on 20 kills. The bounty is up to 1,000 XP!", BountyBoard.Describe(new(BountyChangeKind.Raised, Leader, 20, 1000), "Ann"));
		Assert.AreEqual("Ann's 6-kill streak ended and the 300 XP bounty went unclaimed.", BountyBoard.Describe(new(BountyChangeKind.Lost, Leader, 6, 300), "Ann"));
		Assert.AreEqual("Ann's 6-kill streak ended and the 300 XP bounty went unclaimed.", BountyBoard.Describe(new(BountyChangeKind.Collected, Leader, 6, 300, Hunter), "Ann"));
	}

	[TestMethod]
	public void SettlingPaysCollectedBountiesAndAnnouncesTheRest()
	{
		List<string> announced = [];
		List<(BountyChange Change, string Holder)> paid = [];
		BountyChange placed = new(BountyChangeKind.Placed, Leader, 5, 250);
		BountyChange collected = new(BountyChangeKind.Collected, Leader, 7, 350, Hunter);

		BountyPayout Pay(BountyChange change, string holder)
		{
			paid.Add((change, holder));
			return BountyPayout.Paid;
		}

		BountyBoard.Settle([collected, placed], slot => $"P{slot}", _ => HumanId, Pay, announced.Add);

		Assert.HasCount(1, paid);
		Assert.AreEqual((collected, "P1"), paid[0]);
		Assert.HasCount(1, announced);
		Assert.AreEqual(BountyBoard.Describe(placed, "P1"), announced[0]);
	}

	[TestMethod]
	public void ABountyWithNoOneToPayIsAnnouncedAsUnclaimed()
	{
		List<string> announced = [];
		BountyChange collected = new(BountyChangeKind.Collected, Leader, 7, 350, Hunter);

		BountyBoard.Settle([collected], _ => "Ann", _ => HumanId, (_, _) => BountyPayout.Unpaid, announced.Add);

		Assert.HasCount(1, announced);
		Assert.Contains("went unclaimed", announced[0]);
	}

	[TestMethod]
	public void ABotEndingAStreakIsAnnouncedToEveryone()
	{
		List<string> announced = [];
		BountyChange collected = new(BountyChangeKind.Collected, Leader, 7, 350, Hunter);
		Dictionary<int, (ulong Id, string Name)> players = new()
		{
			[Leader] = (HumanId, "Ann"),
			[Hunter] = (BotIds.For("Muhlik"), "Muhlik"),
		};

		BountyBoard.Settle([collected], slot => players[slot].Name, slot => players[slot].Id, (_, _) => BountyPayout.PaidToBot, announced.Add);

		Assert.HasCount(1, announced);
		Assert.AreEqual("Ann's 7-kill streak was ended by Muhlik [BOT], who collected the 350 XP bounty.", announced[0]);
	}

	[TestMethod]
	public void BoardLinesMarkABotHolder()
	{
		List<string> announced = [];
		BountyChange placed = new(BountyChangeKind.Placed, Leader, 5, 250);

		BountyBoard.Settle([placed], _ => "Muhlik", _ => BotIds.For("Muhlik"), (_, _) => BountyPayout.Paid, announced.Add);

		Assert.AreEqual("Muhlik [BOT] leads with a 5-kill streak. End it for a 250 XP bounty!", announced.Single());
	}

	[TestMethod]
	public void ACollectedBountyKeepsTheHoldersId()
	{
		ulong holderId = BotIds.For("Muhlik");

		ProgressionResult result = TestHelpers.Engine().ApplyBounty(TestHelpers.Player(), "Muhlik", 5, 250, holderId);

		Assert.AreEqual(holderId, result.Notices.Single(n => n.Kind == NoticeKind.BountyCollected).PlayerId);
	}

	[TestMethod]
	public void ATeamkillEndsTheStreakWithoutPaying()
	{
		BountyBoard board = Board();
		Streak(board, Leader, 5);

		IReadOnlyList<BountyChange> changes = board.Kill(Hunter, Leader, killerUntracked: false, teamkill: true, killerLoaded: true);

		Assert.AreEqual(BountyChangeKind.Lost, changes.Single().Kind);
		Assert.AreEqual(0, board.StreakOf(Hunter));
	}

	[TestMethod]
	public void AHolderWhoTeamkillsHearsNoRaise()
	{
		BountyBoard board = Board();
		Streak(board, Leader, 5);

		IReadOnlyList<BountyChange> changes = board.Kill(Leader, Hunter, killerUntracked: false, teamkill: true, killerLoaded: true);

		Assert.IsEmpty(changes);
		Assert.AreEqual(5, board.StreakOf(Leader));
		Assert.AreEqual(Leader, board.HolderSlot);
	}

	[TestMethod]
	public void AKillerWhoseProgressHasntLoadedStillScoresButCantCollect()
	{
		BountyBoard board = Board();
		Streak(board, Leader, 5);

		IReadOnlyList<BountyChange> changes = board.Kill(Hunter, Leader, killerUntracked: false, teamkill: false, killerLoaded: false);

		Assert.AreEqual(BountyChangeKind.Lost, changes.Single().Kind);
		Assert.AreEqual(1, board.StreakOf(Hunter));
	}

	[TestMethod]
	public void AWorthlessBountyPaysNothing()
	{
		ProgressionResult result = TestHelpers.Engine().ApplyBounty(TestHelpers.Player(), "Leader", 5, 0);

		Assert.IsEmpty(result.Notices);
		Assert.AreEqual(0, result.XpGained);
	}

	[TestMethod]
	public void ACollectedBountyIsTheMapsBestMomentOverACommonSkillShot()
	{
		ProgressionEngine engine = TestHelpers.Engine();
		PlayerProgress player = TestHelpers.Player();
		RecapTracker recap = new(DateTime.UtcNow);

		recap.Add(engine.ApplyCombat(player, TestHelpers.Kill("ak47") with { IsHeadshot = true }));
		recap.Add(engine.ApplyBounty(player, "Leader", 5, 250));

		Assert.AreEqual("Leader's bounty", recap.Finish(TestHelpers.SteamId, "Tester", "de_dust2", 1, 0, DateTime.UtcNow).Best);
	}
}
