// Copyright (c) 2023-2026 ktsu-dev contributors

namespace ktsu.CounterStrikeProgression.Core.Tracking;

using System.Globalization;
using ktsu.CounterStrikeProgression.Core.Panel;

/// <summary>
/// What happened to the bounty.
/// </summary>
internal enum BountyChangeKind
{
	/// <summary>A player became the leader and now carries the bounty.</summary>
	Placed = 0,

	/// <summary>The holder's streak reached another multiple of the starting kills, so the bounty grew.</summary>
	Raised,

	/// <summary>Another player ended the holder's streak and collects the bounty.</summary>
	Collected,

	/// <summary>The holder's streak ended with no one to pay, such as a suicide, an untracked bot, or leaving.</summary>
	Lost,
}

/// <summary>
/// What paying a collected bounty came to.
/// </summary>
internal enum BountyPayout
{
	/// <summary>No collector was found to pay, so the bounty went unclaimed.</summary>
	Unpaid = 0,

	/// <summary>A human collected it, and their own result announces it.</summary>
	Paid,

	/// <summary>A bot persona collected it. Its own result is never announced, so the board announces it.</summary>
	PaidToBot,
}

/// <summary>
/// One change to the bounty.
/// </summary>
/// <param name="Kind">What happened.</param>
/// <param name="HolderSlot">The slot of the player who carries, or carried, the bounty.</param>
/// <param name="Kills">The holder's life streak.</param>
/// <param name="Xp">What the bounty is worth.</param>
/// <param name="CollectorSlot">The slot of the player who collects it, for <see cref="BountyChangeKind.Collected"/>.</param>
internal sealed record BountyChange(BountyChangeKind Kind, int HolderSlot, int Kills, long Xp, int? CollectorSlot = null);

/// <summary>
/// Puts a bounty on the player with the longest current life streak, once it reaches
/// <see cref="ProgressionSettings.BountyStartKills"/>, and pays it to whoever ends that streak.
/// </summary>
/// <remarks>
/// The bounty is worth <see cref="ProgressionSettings.BountyXpPerKill"/> for every kill in the streak, so it grows
/// with each kill. When another player's streak passes the holder's, the bounty moves to them. When the holder's
/// streak ends, the next longest streak still over the threshold takes it. A bot with a persona carries and collects a bounty like a human, and a bot
/// without one never does. Ties keep the current holder, and otherwise go to the lowest slot.
/// </remarks>
/// <param name="settings">The bounty settings.</param>
internal sealed class BountyBoard(ProgressionSettings settings)
{
	private readonly Dictionary<int, int> streaks = [];

	/// <summary>Gets the slot of the player carrying the bounty, or <see langword="null"/> when no one is.</summary>
	public int? HolderSlot { get; private set; }

	/// <summary>Gets a value indicating whether bounties run.</summary>
	public bool Enabled => (settings.BountyStartKills > 0) && (settings.BountyXpPerKill > 0);

	/// <summary>
	/// Gets a player's current life streak.
	/// </summary>
	/// <param name="slot">The player's slot.</param>
	/// <returns>Their kills since they last died, or 0 for an untracked bot.</returns>
	public int StreakOf(int slot) => streaks.GetValueOrDefault(slot);

	/// <summary>
	/// Gets what a bounty on a streak is worth.
	/// </summary>
	/// <param name="kills">The streak.</param>
	/// <returns>The rank XP.</returns>
	public long Value(int kills) => (long)kills * settings.BountyXpPerKill;

	/// <summary>
	/// Records a kill, which ends the victim's streak and adds to the killer's.
	/// </summary>
	/// <param name="killerSlot">The killer's slot.</param>
	/// <param name="victimSlot">The victim's slot.</param>
	/// <param name="killerUntracked">Whether the killer is a bot with no persona, which neither carries nor collects a bounty.</param>
	/// <param name="teamkill">Whether the victim was the killer's teammate, which neither adds to a streak nor pays.</param>
	/// <param name="killerLoaded">Whether the killer's progress has loaded, without which a bounty can't be paid.</param>
	/// <returns>What happened to the bounty, in order.</returns>
	public IReadOnlyList<BountyChange> Kill(int killerSlot, int victimSlot, bool killerUntracked, bool teamkill, bool killerLoaded)
	{
		List<BountyChange> changes = [];
		if (!Enabled)
		{
			return changes;
		}

		bool scores = !killerUntracked && !teamkill && (killerSlot != victimSlot);
		EndStreak(victimSlot, scores && killerLoaded ? killerSlot : null, changes);
		if (scores)
		{
			streaks[killerSlot] = StreakOf(killerSlot) + 1;
		}

		// A kill that didn't add to the streak, such as a team kill, mustn't announce a raise.
		Elect(scores ? killerSlot : null, changes);
		return changes;
	}

	/// <summary>
	/// Ends the streak of a player who left, or who died with no one to pay, such as from a fall or a suicide.
	/// </summary>
	/// <param name="slot">The player's slot.</param>
	/// <returns>What happened to the bounty, in order.</returns>
	public IReadOnlyList<BountyChange> Drop(int slot)
	{
		List<BountyChange> changes = [];
		if (!Enabled)
		{
			return changes;
		}

		EndStreak(slot, collector: null, changes);
		Elect(killerSlot: null, changes);
		return changes;
	}

	/// <summary>
	/// Pays each collected bounty to its collector, and tells everyone about every other change, and about a bot
	/// persona ending a streak, since a bot's own result is never announced.
	/// </summary>
	/// <param name="changes">What the board returned.</param>
	/// <param name="nameOf">Gets a player's name from their slot.</param>
	/// <param name="idOf">Gets a player's id from their slot, which marks a bot persona's name in chat.</param>
	/// <param name="pay">Pays a collected bounty, given the holder's name, and says who it paid.</param>
	/// <param name="announce">Tells the whole server a line.</param>
	public static void Settle(IReadOnlyList<BountyChange> changes, Func<int, string> nameOf, Func<int, ulong> idOf, Func<BountyChange, string, BountyPayout> pay, Action<string> announce)
	{
		Ensure.NotNull(changes);
		Ensure.NotNull(nameOf);
		Ensure.NotNull(idOf);
		Ensure.NotNull(pay);
		Ensure.NotNull(announce);

		string ChatName(int slot) => ChatReports.PlayerName(idOf(slot), nameOf(slot));

		foreach (BountyChange change in changes)
		{
			if (change.Kind != BountyChangeKind.Collected)
			{
				announce(Describe(change, ChatName(change.HolderSlot)));
				continue;
			}

			switch (pay(change, nameOf(change.HolderSlot)))
			{
				case BountyPayout.Unpaid:
					announce(Describe(change, ChatName(change.HolderSlot)));
					break;

				case BountyPayout.PaidToBot when change.CollectorSlot is int collector:
					announce(DescribeBotCollected(change, ChatName(change.HolderSlot), ChatName(collector)));
					break;

				default:
					break;
			}
		}
	}

	/// <summary>
	/// Gets the chat line for a bot persona ending a streak and collecting its bounty.
	/// </summary>
	/// <param name="change">The collected bounty.</param>
	/// <param name="holderName">The chat name of the player whose streak ended.</param>
	/// <param name="botName">The bot's chat name, marked as a bot.</param>
	/// <returns>The line.</returns>
	public static string DescribeBotCollected(BountyChange change, string holderName, string botName)
	{
		Ensure.NotNull(change);
		Ensure.NotNull(holderName);
		Ensure.NotNull(botName);

		string xp = change.Xp.ToString("N0", CultureInfo.InvariantCulture);
		return $"{holderName}'s {change.Kills}-kill streak was ended by {botName}, who collected the {xp} XP bounty.";
	}

	/// <summary>
	/// Gets the chat line for a bounty that was placed, grew, or went unclaimed. A collected bounty is announced with
	/// the collector's result instead, or with <see cref="DescribeBotCollected"/> for a bot persona, so one with no
	/// collector to pay reads as unclaimed.
	/// </summary>
	/// <param name="change">What happened.</param>
	/// <param name="holderName">The name of the player who carries, or carried, the bounty.</param>
	/// <returns>The line.</returns>
	public static string Describe(BountyChange change, string holderName)
	{
		Ensure.NotNull(change);
		Ensure.NotNull(holderName);

		string xp = change.Xp.ToString("N0", CultureInfo.InvariantCulture);
		return change.Kind switch
		{
			BountyChangeKind.Placed => $"{holderName} leads with a {change.Kills}-kill streak. End it for a {xp} XP bounty!",
			BountyChangeKind.Raised => $"{holderName} is on {change.Kills} kills. The bounty is up to {xp} XP!",
			_ => $"{holderName}'s {change.Kills}-kill streak ended and the {xp} XP bounty went unclaimed.",
		};
	}

	/// <summary>
	/// Forgets every streak, such as when a new map starts.
	/// </summary>
	public void Clear()
	{
		streaks.Clear();
		HolderSlot = null;
	}

	private void EndStreak(int slot, int? collector, List<BountyChange> changes)
	{
		int kills = StreakOf(slot);
		streaks.Remove(slot);
		if (HolderSlot != slot)
		{
			return;
		}

		HolderSlot = null;
		BountyChangeKind kind = (collector is int c) && (c != slot) ? BountyChangeKind.Collected : BountyChangeKind.Lost;
		changes.Add(new(kind, slot, kills, Value(kills), kind == BountyChangeKind.Collected ? collector : null));
	}

	private void Elect(int? killerSlot, List<BountyChange> changes)
	{
		int holderKills = HolderSlot is int holder ? StreakOf(holder) : 0;
		(int Slot, int Kills)? leader = streaks
			.Where(s => (s.Value >= settings.BountyStartKills) && (s.Value > holderKills))
			.OrderByDescending(s => s.Value)
			.ThenBy(s => s.Key)
			.Select(s => ((int, int)?)(s.Key, s.Value))
			.FirstOrDefault();

		if (leader is (int slot, int kills))
		{
			HolderSlot = slot;
			changes.Add(new(BountyChangeKind.Placed, slot, kills, Value(kills)));
			return;
		}

		// The holder's own kill keeps the bounty growing, and every so often the server hears about it.
		if ((HolderSlot is int current) && (killerSlot == current) && ((holderKills % settings.BountyStartKills) == 0))
		{
			changes.Add(new(BountyChangeKind.Raised, current, holderKills, Value(holderKills)));
		}
	}
}
