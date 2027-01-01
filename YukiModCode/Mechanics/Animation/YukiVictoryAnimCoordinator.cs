using System;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace YukiMod.YukiModCode.Mechanics.Animation;

public static class YukiVictoryAnimCoordinator
{
	private sealed class State
	{
		public bool TeleportActive;
		public Action? PendingVictory;
	}

	private static readonly ConditionalWeakTable<Creature, State> States = new();

	public static void MarkTeleportStart(Creature creature)
	{
		if (creature == null)
		{
			return;
		}
		try
		{
			State s = States.GetOrCreateValue(creature);
			s.TeleportActive = true;
		}
		catch
		{
		}
	}

	internal static void CancelForRoomExit(Creature creature) => States.Remove(creature);

	public static void MarkTeleportEnd(Creature creature)
	{
		if (creature == null || !States.TryGetValue(creature, out State? state)) return;
		state.TeleportActive = false;
		var pending = state.PendingVictory;
		state.PendingVictory = null;
		if (pending == null) return;

		void PlayIfCurrent()
		{
			if (States.TryGetValue(creature, out var current) && ReferenceEquals(current, state) && !current.TeleportActive)
				pending();
		}
		try { Callable.From(PlayIfCurrent).CallDeferred(); }
		catch { PlayIfCurrent(); }
	}

	public static void PlayOrDeferVictory(Creature creature, Action playVictory)
	{
		if (creature == null || playVictory == null)
		{
			return;
		}

		try
		{
			State s = States.GetOrCreateValue(creature);
			if (s.TeleportActive)
			{
				s.PendingVictory = playVictory;
				YukiMeleeTeleportAttackPatch.TryReturnToOriginForVictory(creature);
				return;
			}
		}
		catch
		{
		}

		playVictory();
	}
}

