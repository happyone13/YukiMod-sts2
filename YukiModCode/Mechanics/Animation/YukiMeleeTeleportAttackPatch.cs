using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using cznlib.CombatMotion;
using YukiMod.YukiModCode.Cards;
using YukiMod.YukiModCode.Services;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using YukiMod.YukiModCode.Mechanics.Skins;
using YukiMod.YukiModCode.Mechanics.Vfx;

namespace YukiMod.YukiModCode.Mechanics.Animation;

[HarmonyPatch]
public static class YukiMeleeTeleportAttackPatch
{
	private const string U2AttackId = "u2_attack";
	private const string U2ReadyAnim = "u2_attack_ready";
	private const string U2PlayAnim = "u2_attack_play";
	private const string U2EndAnim = "u2_attack_end";
	private const string U2VfxAnim = "animation";
	private const string U2ReadyF = "res://YukiMod/ArtWorks/modspine/tscn_point/effect_scenes/yuki/yuki_u2_attack_ready_f.tscn";
	private const string U2ReadyTargetF = "res://YukiMod/ArtWorks/modspine/tscn_point/effect_scenes/yuki/yuki_u2_attack_ready_target.tscn";
	private const string U2PlayTargetB = "res://YukiMod/ArtWorks/modspine/tscn_point/effect_scenes/yuki/yuki_u2_attack_play_target_b.tscn";
	private const string U2PlayTargetF1 = "res://YukiMod/ArtWorks/modspine/tscn_point/effect_scenes/yuki/yuki_u2_attack_play_target_f1.tscn";
	private const string U2PlayTargetF2 = "res://YukiMod/ArtWorks/modspine/tscn_point/effect_scenes/yuki/yuki_u2_attack_play_target_f2.tscn";
	private static readonly HashSet<string> Warned = new HashSet<string>(StringComparer.Ordinal);
	private static readonly Random Rng = new Random();
	private static readonly AsyncLocal<MegaCrit.Sts2.Core.Commands.Builders.AttackCommand?> CurrentAttackCommand = new();
	private static readonly AsyncLocal<int> AttackCommandDepth = new();
	private static readonly AsyncLocal<bool> InTeleportProxy = new();

	private sealed class MeleeSession
	{
		public bool HasOrigin;
		public Vector2 OriginGlobalPos;
		public bool HasOriginalLayer;
		public int OriginalZIndex;
		public bool OriginalZAsRelative;
		public bool HasOriginFoot;
		public Vector2 OriginFootPos;
		public int LastRequestId;
		public readonly CznImpactWait Impact = new();
		public bool Teleported;
		public bool ReadyPlaying;
		public int ReadyWatchId;
		public int TargetSignature;
		public bool UseFootAnchor;
		public Vector2 LatestTargetCenter;
		public bool HasPlannedTeleport;
		public Vector2 PlannedTeleportGlobalPos;
		public string ActivePlayAnim = "";
		public string ActiveAttackPlayB = "";
		public string ActiveAttackPlayF = "";
		public bool ReadyTeleportedByEvent;
		public bool StepPlayerMovePlayed;
		public MegaSprite? ReadyEmitter;
		public Callable ReadyEventCb;
		public MegaSprite? PlayEmitter;
		public Callable PlayEventCb;
		public int PendingDeferredTeleportForRequestId;
		public bool Logged;
		public ChaosTeleportAttackProfile? Profile;
	}

	private static readonly ConditionalWeakTable<Creature, MeleeSession> Sessions = new();
	private sealed class FootAnchorCache
	{
		public bool Initialized;
		public Vector2 OffsetAtScale1;
	}

	private static readonly ConditionalWeakTable<Creature, FootAnchorCache> TargetFootCache = new();
	private static FieldInfo? StateMachineThisField;
	private static readonly MethodInfo? TriggerAnimMethod = AccessTools.Method(typeof(CreatureCmd), nameof(CreatureCmd.TriggerAnim), new[] { typeof(Creature), typeof(string), typeof(float) });
	private static readonly MethodInfo? ProxyMethod = AccessTools.Method(typeof(YukiMeleeTeleportAttackPatch), nameof(TriggerAnimProxy));

	public static IEnumerable<string> GetPreloadScenePaths()
	{
		foreach (string scenePath in ChaosTeleportAttackProfiles.GetPreloadScenePaths())
		{
			yield return scenePath;
		}

		yield return U2ReadyF;
		yield return U2ReadyTargetF;
		yield return U2PlayTargetB;
		yield return U2PlayTargetF1;
		yield return U2PlayTargetF2;
	}

	public static bool TryReturnToOriginForVictory(Creature attacker)
	{
		if (attacker == null)
		{
			return false;
		}

		try
		{
			if (!Sessions.TryGetValue(attacker, out MeleeSession? session) ||
			    session == null ||
			    !session.HasOrigin ||
			    !TryGetRoomAndNode(attacker, out _, out NCreature attackerNode))
			{
				return false;
			}

			Vector2 origin = session.OriginGlobalPos;

			// Invalidate every outstanding watcher/position lock before restoring the node.
			// Otherwise a final process-frame callback can move Yuki back beside the target
			// after the victory animation has already started.
			session.LastRequestId++;
			DisconnectEvents(session);

			RestoreLayer(attackerNode, session);
			session.Teleported = false;
			session.HasOrigin = false;
			session.HasOriginFoot = false;
			session.OriginFootPos = Vector2.Zero;
			session.ReadyPlaying = false;
			session.TargetSignature = 0;
			session.UseFootAnchor = false;
			session.HasPlannedTeleport = false;
			session.PlannedTeleportGlobalPos = Vector2.Zero;
			session.ReadyTeleportedByEvent = false;
			session.StepPlayerMovePlayed = false;
			session.ActivePlayAnim = "";
			session.ActiveAttackPlayB = "";
			session.ActiveAttackPlayF = "";
			session.PendingDeferredTeleportForRequestId = 0;

			GetModelRoot(attackerNode).GlobalPosition = origin;
			YukiVictoryAnimCoordinator.MarkTeleportEnd(attacker);
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static MethodBase? TargetMethod()
	{
		MethodInfo? execute = AccessTools.Method(typeof(AttackCommand), nameof(AttackCommand.Execute));
		if (execute == null)
		{
			return null;
		}

		AsyncStateMachineAttribute? attr = execute.GetCustomAttribute<AsyncStateMachineAttribute>();
		if (attr?.StateMachineType == null)
		{
			return null;
		}

		StateMachineThisField = attr.StateMachineType
			.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
			.FirstOrDefault(f => f.FieldType == typeof(AttackCommand));

		return AccessTools.Method(attr.StateMachineType, "MoveNext");
	}

	[HarmonyTranspiler]
	public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
	{
		if (TriggerAnimMethod == null || ProxyMethod == null || StateMachineThisField == null)
		{
			return instructions;
		}

		List<CodeInstruction> list = instructions.ToList();
		for (int i = 0; i < list.Count; i++)
		{
			if (!list[i].Calls(TriggerAnimMethod))
			{
				continue;
			}

			list.Insert(i, new CodeInstruction(OpCodes.Ldarg_0));
			list.Insert(i + 1, new CodeInstruction(OpCodes.Ldfld, StateMachineThisField));
			i += 2;
			list[i] = new CodeInstruction(OpCodes.Call, ProxyMethod);
		}
		return list;
	}

	[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand), nameof(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand.Execute))]
	private static class AttackCommandExecuteContextPatch
	{
		public static void Prefix(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand __instance)
		{
			int d = AttackCommandDepth.Value;
			AttackCommandDepth.Value = d + 1;
			if (d == 0)
			{
				CurrentAttackCommand.Value = __instance;
			}
		}

		public static void Postfix(ref Task<MegaCrit.Sts2.Core.Commands.Builders.AttackCommand> __result)
		{
			__result = Wrap(__result);
		}

		private static async Task<MegaCrit.Sts2.Core.Commands.Builders.AttackCommand> Wrap(Task<MegaCrit.Sts2.Core.Commands.Builders.AttackCommand> inner)
		{
			try
			{
				return await inner.ConfigureAwait(false);
			}
			finally
			{
				int d = AttackCommandDepth.Value - 1;
				AttackCommandDepth.Value = d < 0 ? 0 : d;
				if (AttackCommandDepth.Value == 0)
				{
					CurrentAttackCommand.Value = null;
				}
			}
		}
	}

	[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.TriggerAnim), new[] { typeof(Creature), typeof(string), typeof(float) })]
	private static class CreatureCmdTriggerAnimPatch
	{
		public static bool Prefix(Creature creature, string triggerName, float waitTime, ref Task __result)
		{
			if (InTeleportProxy.Value)
			{
				return true;
			}

			if (creature == null || triggerName == null)
			{
				return true;
			}

			if (!IsAttackTrigger(triggerName))
			{
				return true;
			}

			MegaCrit.Sts2.Core.Commands.Builders.AttackCommand? command = CurrentAttackCommand.Value;
			if (command == null)
			{
				return true;
			}

			if (command.ModelSource is not CardModel card)
			{
				return true;
			}

			ChaosTeleportAttackProfile? profile = ChaosTeleportAttackProfiles.Resolve(card);
			if (profile == null)
			{
				return true;
			}

			if (YukiSkinRegistry.ActiveUsesCustomCombatRuntime)
			{
				return true;
			}

			if (!ShouldUseYukiMeleeVisuals(creature))
			{
				WarnOnce($"visuals:{RuntimeHelpers.GetHashCode(creature)}", $"[{YukiModInfo.ModId}] MeleeTeleport fallback: attacker does not use Yuki melee visuals attacker={creature}");
				return true;
			}

			if (string.Equals(profile.Value.Id, U2AttackId, StringComparison.Ordinal))
			{
				__result = RunWithTeleportProxyGuard(() => TryRunU2Attack(creature, waitTime, command));
				return false;
			}

			__result = RunWithTeleportProxyGuard(() => TryRunMeleeTeleportAttack(creature, triggerName, waitTime, command, card, profile.Value));
			return false;
		}
	}

	private static async Task RunWithTeleportProxyGuard(Func<Task> taskFactory)
	{
		bool prev = InTeleportProxy.Value;
		InTeleportProxy.Value = true;
		try
		{
			Task task = taskFactory();
			await task.ConfigureAwait(false);
		}
		finally
		{
			InTeleportProxy.Value = prev;
		}
	}

	public static Task TriggerAnimProxy(Creature creature, string triggerName, float waitTime, AttackCommand command)
	{
		if (IsAttackTrigger(triggerName) && YukiReplayVisuals.ShouldSkip(creature))
			return Task.CompletedTask;

		if (TriggerAnimMethod == null)
		{
			return Task.CompletedTask;
		}

		if (command == null || creature == null || triggerName == null)
		{
			return Task.CompletedTask;
		}

		if (!IsAttackTrigger(triggerName))
		{
			return CreatureCmd.TriggerAnim(creature, triggerName, waitTime);
		}

		if (command.ModelSource is not CardModel card)
		{
			return CreatureCmd.TriggerAnim(creature, triggerName, waitTime);
		}

		ChaosTeleportAttackProfile? profile = ChaosTeleportAttackProfiles.Resolve(card);
		if (profile == null)
		{
			return CreatureCmd.TriggerAnim(creature, triggerName, waitTime);
		}

		if (YukiSkinRegistry.ActiveUsesCustomCombatRuntime)
		{
			return RunWithTeleportProxyGuard(() => CreatureCmd.TriggerAnim(creature, triggerName, waitTime));
		}

		if (!ShouldUseYukiMeleeVisuals(creature))
		{
			WarnOnce($"visuals:{RuntimeHelpers.GetHashCode(creature)}", $"[{YukiModInfo.ModId}] MeleeTeleport fallback: attacker does not use Yuki melee visuals attacker={creature}");
			return RunWithTeleportProxyGuard(() => CreatureCmd.TriggerAnim(creature, triggerName, waitTime));
		}

		if (string.Equals(profile.Value.Id, U2AttackId, StringComparison.Ordinal))
		{
			return RunWithTeleportProxyGuard(() => TryRunU2Attack(creature, waitTime, command));
		}

		try
		{
			MeleeSession session = Sessions.GetOrCreateValue(creature);
			session.Profile = profile;
			if (!session.Logged)
			{
				session.Logged = true;
				Log.Info($"[{YukiModInfo.ModId}] MeleeTeleport: card={card.Id.Entry} profile={profile.Value.Id} attacker={creature} hasSpine={(NCombatRoom.Instance?.GetCreatureNode(creature)?.HasSpineAnimation ?? false)}");
			}
		}
		catch
		{
		}

		return RunWithTeleportProxyGuard(() => TryRunMeleeTeleportAttack(creature, triggerName, waitTime, command, card, profile.Value));
	}

	private static bool IsAttackTrigger(string triggerName)
	{
		return string.Equals(triggerName, "Attack", StringComparison.Ordinal)
		       || triggerName.StartsWith("Attack", StringComparison.Ordinal);
	}

	private static Task TryRunU2Attack(Creature attacker, float waitTime, AttackCommand command)
	{
		try
		{
			if (!TryGetRoomAndNode(attacker, out NCombatRoom room, out NCreature attackerNode))
			{
				return CreatureCmd.TriggerAnim(attacker, "Attack", waitTime);
			}

			if (!HasU2AttackAnims(attackerNode))
			{
				return CreatureCmd.TriggerAnim(attacker, "Attack", waitTime);
			}

			Creature? target = TryGetPrimaryTarget(command);
			if (target == null || !target.IsAlive)
			{
				List<Creature> targets = GetAliveTargets(command);
				if (targets.Count > 0)
				{
					target = targets[0];
				}
			}

			if (target == null)
			{
				return CreatureCmd.TriggerAnim(attacker, "Attack", waitTime);
			}

			MeleeSession session = Sessions.GetOrCreateValue(attacker);
			bool pendingReturnToOrigin = session.Teleported && session.HasOrigin;
			Vector2 pendingOrigin = session.OriginGlobalPos;
			ChaosTeleportAttackProfile pendingReturnProfile = session.Profile ?? ChaosTeleportAttackProfiles.Default;
			session.Profile = ChaosTeleportAttackProfiles.U2Attack;
			int requestId = BeginRequest(session);
			session.Teleported = false;
			session.ReadyPlaying = false;
			session.HasPlannedTeleport = false;
			session.PlannedTeleportGlobalPos = Vector2.Zero;
			session.PendingDeferredTeleportForRequestId = 0;
			session.ReadyTeleportedByEvent = false;
			session.StepPlayerMovePlayed = false;

			StartU2Sequence(attacker, requestId, room, attackerNode, target, pendingReturnToOrigin, pendingOrigin, pendingReturnProfile);
			float timeout = Mathf.Max(Mathf.Max(waitTime, attackerNode.GetCurrentAnimationLength()), 0.25f) + 1.0f;
			return WaitForDamage(session, requestId, timeout);
		}
		catch
		{
			return CreatureCmd.TriggerAnim(attacker, "Attack", waitTime);
		}
	}

	private static async void StartU2Sequence(Creature attacker, int requestId, NCombatRoom room, NCreature attackerNode, Creature target, bool pendingReturnToOrigin, Vector2 pendingOrigin, ChaosTeleportAttackProfile pendingReturnProfile)
	{
		try
		{
			if (!GodotObject.IsInstanceValid(attackerNode))
			{
				return;
			}

			NCreature? targetNode = null;
			try
			{
				targetNode = room.GetCreatureNode(target);
			}
			catch
			{
				targetNode = null;
			}

			if (targetNode == null || !GodotObject.IsInstanceValid(targetNode))
			{
				return;
			}

			float attackerScale = GetChaosEffUniformScale(attackerNode, ChaosTeleportAttackProfiles.U2Attack.UniformScaleMultiplier);
			float targetScale = GetChaosEffUniformScale(targetNode, ChaosTeleportAttackProfiles.U2Attack.UniformScaleMultiplier);

			Vector2 attackerPos = GetFootPos(attackerNode);
			Vector2 targetPos = GetTargetVfxPos(targetNode);

			attackerNode.SpineAnimation.SetAnimation(U2ReadyAnim, loop: false);
			PlayU2ReadyVfx(room, attackerPos, attackerScale, targetPos, targetScale);

			float readyLen = Mathf.Max(attackerNode.GetCurrentAnimationLength(), 0.01f);
			await Cmd.CustomScaledWait(readyLen, readyLen);

			if (!Sessions.TryGetValue(attacker, out MeleeSession? s) || s == null || s.LastRequestId != requestId ||
			    !TryGetRoomAndNode(attacker, out room, out attackerNode))
			{
				return;
			}

			attackerNode.SpineAnimation.SetAnimation(U2PlayAnim, loop: false);
			float playLen = Mathf.Max(attackerNode.GetCurrentAnimationLength(), 0.01f);
			PlayU2PlayVfxPhase1(room, targetPos, targetScale);
			TryTriggerTargetHitFx(target);
			s.Impact.Signal(requestId);

			float phaseDelay = Mathf.Clamp(playLen * 0.5f, 0.08f, Mathf.Max(0.08f, playLen));
			await Cmd.CustomScaledWait(phaseDelay, playLen);

			if (!Sessions.TryGetValue(attacker, out s) || s == null || s.LastRequestId != requestId ||
			    !TryGetRoomAndNode(attacker, out room, out attackerNode))
			{
				return;
			}

			PlayU2PlayVfxPhase2(room, targetPos, targetScale);
			TryTriggerTargetHitFx(target);

			float rest = Mathf.Max(playLen - phaseDelay, 0.08f);
			await Cmd.CustomScaledWait(rest, playLen);

			if (!Sessions.TryGetValue(attacker, out s) || s == null || s.LastRequestId != requestId ||
			    !TryGetRoomAndNode(attacker, out room, out attackerNode))
			{
				return;
			}

			attackerNode.SpineAnimation.SetAnimation(U2EndAnim, loop: false);
			TryAddIdleLoop(attackerNode);

			if (pendingReturnToOrigin && pendingOrigin != Vector2.Zero)
			{
				float endLen = Mathf.Max(attackerNode.GetCurrentAnimationLength(), 0.01f);
				await Cmd.CustomScaledWait(endLen, endLen);

				if (!Sessions.TryGetValue(attacker, out s) || s == null || s.LastRequestId != requestId)
				{
					return;
				}

				if (!TryGetRoomAndNode(attacker, out room, out attackerNode))
				{
					YukiVictoryAnimCoordinator.MarkTeleportEnd(attacker);
					return;
				}

				RestoreLayer(attackerNode, s);
				GetModelRoot(attackerNode).GlobalPosition = pendingOrigin;
				TryAddIdleLoop(attackerNode);

				float uniformScale = GetChaosEffUniformScale(attackerNode, pendingReturnProfile.UniformScaleMultiplier);
				Vector2 endFoot = GetFootPos(attackerNode);
				PlayReturnVfxAtOrigin(room, endFoot, pendingReturnProfile, uniformScale);

				s.Teleported = false;
				s.HasOrigin = false;
				s.HasOriginFoot = false;
				s.OriginFootPos = Vector2.Zero;
				s.ReadyPlaying = false;
				s.TargetSignature = 0;
				s.UseFootAnchor = false;
				s.HasPlannedTeleport = false;
				s.PlannedTeleportGlobalPos = Vector2.Zero;
				s.ReadyTeleportedByEvent = false;
				s.StepPlayerMovePlayed = false;
				s.ActivePlayAnim = "";
				s.ActiveAttackPlayB = "";
				s.ActiveAttackPlayF = "";
				s.PendingDeferredTeleportForRequestId = 0;

				YukiVictoryAnimCoordinator.MarkTeleportEnd(attacker);
			}
		}
		catch
		{
		}
	}

	private static void TryQueueIdleLoop(NCreature creatureNode)
	{
		try
		{
			if (!GodotObject.IsInstanceValid(creatureNode) || !creatureNode.HasSpineAnimation)
				return;

			MegaSprite sprite;
			try
			{
				sprite = new MegaSprite(creatureNode);
			}
			catch
			{
				return;
			}

			foreach (var anim in new[] { "idle_loop", "b_idle", "idle" })
			{
				try
				{
					if (!sprite.HasAnimation(anim))
						continue;

					creatureNode.SpineAnimation.AddAnimation(anim, 0f, loop: true);
					return;
				}
				catch
				{
				}
			}
		}
		catch
		{
		}
	}

	private static void PlayU2ReadyVfx(NCombatRoom room, Vector2 attackerPos, float attackerScale, Vector2 targetPos, float targetScale)
	{
		Node? front = room.CombatVfxContainer;
		if (front != null)
		{
			ChaosOneShotVfx.PlaySpineOneShot(U2ReadyF, U2VfxAnim, front, attackerPos, zIndex: -1, uniformScale: attackerScale);
			ChaosOneShotVfx.PlaySpineOneShot(U2ReadyTargetF, U2VfxAnim, front, targetPos, zIndex: -1, uniformScale: targetScale);
		}
	}

	private static void PlayU2PlayVfxPhase1(NCombatRoom room, Vector2 targetPos, float targetScale)
	{
		PlayOneShotAutoLayer(room, targetPos, U2PlayTargetB, U2VfxAnim, targetScale);
		Node? front = room.CombatVfxContainer;
		if (front != null)
		{
			ChaosOneShotVfx.PlaySpineOneShot(U2PlayTargetF1, U2VfxAnim, front, targetPos, zIndex: -1, uniformScale: targetScale);
		}
	}

	private static void PlayU2PlayVfxPhase2(NCombatRoom room, Vector2 targetPos, float targetScale)
	{
		Node? front = room.CombatVfxContainer;
		if (front != null)
		{
			ChaosOneShotVfx.PlaySpineOneShot(U2PlayTargetF2, U2VfxAnim, front, targetPos, zIndex: -1, uniformScale: targetScale);
		}
	}

	private static Vector2 GetTargetVfxPos(NCreature targetNode)
	{
		try
		{
			return targetNode.VfxSpawnPosition;
		}
		catch
		{
			try
			{
				return targetNode.GlobalPosition;
			}
			catch
			{
				return Vector2.Zero;
			}
		}
	}

	private static Creature? TryGetPrimaryTarget(AttackCommand command)
	{
		try
		{
			var t = command.GetType();
			var p = t.GetProperty("Target", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			if (p?.GetValue(command) is Creature pc && pc.IsAlive)
			{
				return pc;
			}
			var f = t.GetField("Target", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
			        ?? t.GetField("_target", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
			        ?? t.GetField("target", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			if (f?.GetValue(command) is Creature fc && fc.IsAlive)
			{
				return fc;
			}
		}
		catch
		{
		}

		return null;
	}

	private static bool _hitFxMethodResolved;
	private static MethodInfo? _hitFxMethod;

	private static void TryTriggerTargetHitFx(Creature target)
	{
		try
		{
			if (!_hitFxMethodResolved)
			{
				_hitFxMethodResolved = true;
				_hitFxMethod =
					AccessTools.Method(typeof(CreatureCmd), "TriggerHitFx", new[] { typeof(Creature) }) ??
					AccessTools.Method(typeof(CreatureCmd), "TriggerHitVfx", new[] { typeof(Creature) }) ??
					AccessTools.Method(typeof(CreatureCmd), "TriggerHurtFx", new[] { typeof(Creature) }) ??
					AccessTools.Method(typeof(CreatureCmd), "TriggerHurtVfx", new[] { typeof(Creature) });
			}

			if (_hitFxMethod == null)
			{
				return;
			}

			_hitFxMethod.Invoke(null, new object[] { target });
		}
		catch
		{
		}
	}

	private static Task TryRunMeleeTeleportAttack(Creature attacker, string triggerName, float waitTime, AttackCommand command, CardModel card, ChaosTeleportAttackProfile profile)
	{
		try
		{
			if (!TryGetRoomAndNode(attacker, out NCombatRoom room, out NCreature attackerNode))
			{
				WarnOnce($"node:{RuntimeHelpers.GetHashCode(attacker)}", $"[{YukiModInfo.ModId}] MeleeTeleport fallback: missing NCreature/SpineAnimation for attacker={attacker}");
				return CreatureCmd.TriggerAnim(attacker, "Attack", waitTime);
			}

			if (!HasYukiMeleeVisuals(attackerNode))
			{
				WarnOnce($"visuals:{RuntimeHelpers.GetHashCode(attacker)}", $"[{YukiModInfo.ModId}] MeleeTeleport fallback: attacker does not use Yuki melee visuals attacker={attacker}");
				return CreatureCmd.TriggerAnim(attacker, triggerName, waitTime);
			}

			try
			{
				int key = RuntimeHelpers.GetHashCode(attacker);
				if (Warned.Add($"chaoseff:{key}"))
				{
					Marker2D? eff = GetChaosEffMarker(attackerNode);
					string scenePath = "";
					try
					{
						scenePath = attackerNode.Visuals?.SceneFilePath ?? "";
					}
					catch
					{
					}

					Node2D? visuals = null;
					try
					{
						visuals = attackerNode.Visuals;
					}
					catch
					{
					}

					string visualsGlobal = visuals != null ? visuals.GlobalPosition.ToString() : "<null>";

					if (eff != null && GodotObject.IsInstanceValid(eff))
					{
						Log.Info($"[{YukiModInfo.ModId}] ChaosEff: found=true scene='{scenePath}' local={eff.Position} global={eff.GlobalPosition} visualsGlobal={visualsGlobal} creatureGlobal={GetModelRoot(attackerNode).GlobalPosition}");
					}
					else
					{
						Log.Info($"[{YukiModInfo.ModId}] ChaosEff: found=false scene='{scenePath}' visualsGlobal={visualsGlobal} creatureGlobal={GetModelRoot(attackerNode).GlobalPosition}");
					}
				}
			}
			catch
			{
			}

			List<Creature> targets = GetAliveTargets(command);
			if (targets.Count == 0)
			{
				WarnOnce($"targets:{RuntimeHelpers.GetHashCode(attacker)}", $"[{YukiModInfo.ModId}] MeleeTeleport fallback: no alive targets attacker={attacker}");
				return CreatureCmd.TriggerAnim(attacker, "Attack", waitTime);
			}

			MeleeSession session = Sessions.GetOrCreateValue(attacker);
			session.Profile = profile;
			int requestId = BeginRequest(session);
			YukiVictoryAnimCoordinator.MarkTeleportStart(attacker);

			session.HasOriginFoot = false;
			session.OriginFootPos = Vector2.Zero;
			session.ReadyTeleportedByEvent = false;
			session.StepPlayerMovePlayed = false;

			if (profile.ForceLeftmostTarget)
			{
				session.UseFootAnchor = true;
				Vector2 leftFoot = GetLeftmostTargetFoot(room, targets);
				session.LatestTargetCenter = leftFoot != Vector2.Zero ? leftFoot : GetTargetsCenter(room, targets);
			}
			else
			{
				bool useTargetsCenter = profile.ForceTargetsCenter || targets.Count > 1;
				session.UseFootAnchor = !useTargetsCenter;
				session.LatestTargetCenter = useTargetsCenter ? GetTargetsCenter(room, targets) : GetSingleTargetFoot(room, targets[0]);
			}
			int signature = GetTargetSignature(targets);
			if (session.Teleported && session.TargetSignature != signature)
			{
				Vector2 newPos = session.UseFootAnchor
					? ComputeDesiredGlobalPosByFoot(attackerNode, session.LatestTargetCenter, distance: profile.TeleportDistance, attacker.Side)
					: ComputeDesiredGlobalPos(attackerNode, session.LatestTargetCenter, distance: profile.TeleportDistance, attacker.Side);
				GetModelRoot(attackerNode).GlobalPosition = newPos;
			}
			session.TargetSignature = signature;

			if (!session.HasOrigin)
			{
				session.HasOrigin = true;
				session.OriginGlobalPos = GetModelRoot(attackerNode).GlobalPosition;
			}

			try
			{
				InitializePlayVariant(attackerNode, profile, session);
			}
			catch
			{
			}

			bool hasCustom = HasCustomMeleeAnims(attackerNode, profile);

			if (!hasCustom)
			{
				if (!session.Teleported)
				{
					StartVanillaTeleportWatcher(attacker, requestId, waitTime);
				}
				else
				{
					float uniformScale = GetChaosEffUniformScale(attackerNode, profile.UniformScaleMultiplier);
					PlayAttackPlayVfx(room, GetFootPos(attackerNode), profile, session, uniformScale);
					StartVanillaEndWatcher(attacker, requestId, waitTime);
				}

				TryPlayAttackSfx(attacker);
				return CreatureCmd.TriggerAnim(attacker, triggerName, waitTime);
			}

			if (!session.Teleported)
			{
				if (!session.ReadyPlaying)
				{
					session.ReadyPlaying = true;
					session.ReadyWatchId++;
					int watchId = session.ReadyWatchId;
					session.PendingDeferredTeleportForRequestId = requestId;
					Vector2 plannedPos = session.UseFootAnchor
						? ComputeDesiredGlobalPosByFoot(attackerNode, session.LatestTargetCenter, distance: profile.TeleportDistance, attacker.Side)
						: ComputeDesiredGlobalPos(attackerNode, session.LatestTargetCenter, distance: profile.TeleportDistance, attacker.Side);
					session.HasPlannedTeleport = true;
					session.PlannedTeleportGlobalPos = plannedPos;
					attackerNode.SpineAnimation.SetAnimation(profile.ReadyAnim, loop: false);
					StartReadyWatcher(attacker, requestId, watchId);
				}
			}
			else
			{
				string playAnim = GetActivePlayAnim(attackerNode, profile, session);
				attackerNode.SpineAnimation.SetAnimation(playAnim, loop: false);
				float uniformScale = GetChaosEffUniformScale(attackerNode, profile.UniformScaleMultiplier);
				PlayAttackPlayVfx(room, GetFootPos(attackerNode), profile, session, uniformScale);
				if (string.IsNullOrWhiteSpace(profile.DamageEvent))
				{
					session.Impact.Signal(requestId);
				}
				else
				{
					TryConnectPlayEvent(attacker, requestId);
				}
				TryAddIdleLoop(attackerNode);
				StartEndWatcher(attacker, requestId);
			}

			TryPlayAttackSfx(attacker);
			float timeout = Mathf.Max(Mathf.Max(waitTime, attackerNode.GetCurrentAnimationLength()), 0.25f) + 0.5f;
			return WaitForDamage(session, requestId, timeout);
		}
		catch (Exception ex)
		{
			Log.Warn($"[{YukiModInfo.ModId}] Melee teleport fallback: {ex.GetType().Name}: {ex.Message}");
			return CreatureCmd.TriggerAnim(attacker, "Attack", waitTime);
		}
	}

	private static void StartReadyWatcher(Creature attacker, int requestId, int watchId)
	{
		try
		{
			if (!TryGetRoomAndNode(attacker, out _, out NCreature attackerNode))
			{
				return;
			}

			ChaosTeleportAttackProfile profile;
			try
			{
				if (!Sessions.TryGetValue(attacker, out MeleeSession? s) || s?.Profile == null)
				{
					profile = ChaosTeleportAttackProfiles.Default;
				}
				else
				{
					profile = s.Profile.Value;
				}
			}
			catch
			{
				profile = ChaosTeleportAttackProfiles.Default;
			}

			MegaSprite? spine = attackerNode.Visuals.SpineBody;
			if (spine == null)
			{
				float len = Mathf.Max(attackerNode.GetCurrentAnimationLength(), 0.01f);
				StartReadyFallbackByTime(attacker, requestId, watchId, len);
				return;
			}

			try
			{
				if (Sessions.TryGetValue(attacker, out MeleeSession? s) && s != null && !s.HasOriginFoot)
				{
					s.HasOriginFoot = true;
					s.OriginFootPos = GetFootPos(attackerNode);
				}
			}
			catch
			{
			}

			try
			{
				if (!string.IsNullOrWhiteSpace(profile.ReadyTeleportEvent))
				{
					Callable readyEventCb = default;
					readyEventCb = Callable.From<GodotObject, GodotObject, GodotObject, GodotObject>((a, b, c, spineEvent) =>
					{
						try
						{
							if (!TryGetRoomAndNode(attacker, out NCombatRoom room, out NCreature n))
							{
								return;
							}
							if (!Sessions.TryGetValue(attacker, out MeleeSession? session) || session == null)
							{
								return;
							}
							if (session.LastRequestId != requestId ||
							    !session.ReadyPlaying || session.ReadyWatchId != watchId)
							{
								return;
							}
							if (session.ReadyTeleportedByEvent)
							{
								return;
							}

							ChaosTeleportAttackProfile activeProfile = session.Profile ?? profile;
							string eventName = "";
							try
							{
								eventName = new MegaEvent(spineEvent).GetData().GetEventName() ?? "";
							}
							catch
							{
							}
							if (!string.Equals(eventName, activeProfile.ReadyTeleportEvent, StringComparison.Ordinal))
							{
								return;
							}

							try
							{
								if (!session.StepPlayerMovePlayed && !string.IsNullOrWhiteSpace(activeProfile.StepPlayerMoveEvent)
								    && string.Equals(eventName, activeProfile.StepPlayerMoveEvent, StringComparison.Ordinal))
								{
									float us = GetChaosEffUniformScale(n, activeProfile.UniformScaleMultiplier);
									Vector2 pos = session.HasOriginFoot ? session.OriginFootPos : GetFootPos(n);
									ChaosTeleportAttackVfxSet vfx = activeProfile.Vfx;
									PlayOneShotLayers(room, pos, vfx.StepPlayerMoveB, vfx.StepAnimBack, vfx.StepPlayerMoveF, vfx.StepAnimFront, us);
									session.StepPlayerMovePlayed = true;
								}
							}
							catch
							{
							}

							Vector2 plannedGround = session.HasPlannedTeleport
								? session.PlannedTeleportGlobalPos
								: (session.UseFootAnchor
									? ComputeDesiredGlobalPosByFoot(n, session.LatestTargetCenter, distance: activeProfile.TeleportDistance, attacker.Side)
									: ComputeDesiredGlobalPos(n, session.LatestTargetCenter, distance: activeProfile.TeleportDistance, attacker.Side));
							session.HasPlannedTeleport = true;
							session.PlannedTeleportGlobalPos = plannedGround;

							GetModelRoot(n).GlobalPosition = plannedGround + activeProfile.ReadyTeleportOffset;
							session.ReadyTeleportedByEvent = true;

							try
							{
								spine.DisconnectAnimationEvent(readyEventCb);
							}
							catch
							{
							}
							session.ReadyEmitter = null;
							session.ReadyEventCb = default;
						}
						catch
						{
						}
					});

					try
					{
						spine.ConnectAnimationEvent(readyEventCb);
						if (Sessions.TryGetValue(attacker, out MeleeSession? session) && session != null)
						{
							session.ReadyEmitter = spine;
							session.ReadyEventCb = readyEventCb;
						}
					}
					catch
					{
					}
				}
			}
			catch
			{
			}

			ConnectAnimationCompletedOnce(spine, () =>
			{
				try
				{
					if (!TryGetRoomAndNode(attacker, out NCombatRoom room, out attackerNode))
					{
						return;
					}

					if (!Sessions.TryGetValue(attacker, out MeleeSession? session) || session == null)
					{
						return;
					}

					if (session.LastRequestId != requestId ||
					    !session.ReadyPlaying || session.ReadyWatchId != watchId || session.Teleported)
					{
						return;
					}

					ChaosTeleportAttackProfile activeProfile = session.Profile ?? profile;
					float uniformScale = GetChaosEffUniformScale(attackerNode, activeProfile.UniformScaleMultiplier);
					ChaosTeleportAttackVfxSet vfx = activeProfile.Vfx;

					try
					{
						if (session.ReadyEmitter != null)
						{
							spine.DisconnectAnimationEvent(session.ReadyEventCb);
						}
					}
					catch
					{
					}
					session.ReadyEmitter = null;
					session.ReadyEventCb = default;

					Vector2 originFoot = session.HasOriginFoot ? session.OriginFootPos : GetFootPos(attackerNode);
					// The shipped chaos_yuki.skel has no event keys. Fall back once
					// at takeoff when the ready clip did not emit its configured jump.
					if (!session.StepPlayerMovePlayed &&
					    (string.IsNullOrWhiteSpace(activeProfile.StepPlayerMoveEvent) ||
					     activeProfile.StepPlayerMoveEvent == activeProfile.ReadyTeleportEvent))
					{
						PlayOneShotLayers(room, originFoot, vfx.StepPlayerMoveB, vfx.StepAnimBack, vfx.StepPlayerMoveF, vfx.StepAnimFront, uniformScale);
						session.StepPlayerMovePlayed = true;
					}

					Vector2 plannedPos = session.HasPlannedTeleport
						? session.PlannedTeleportGlobalPos
						: (session.UseFootAnchor
							? ComputeDesiredGlobalPosByFoot(attackerNode, session.LatestTargetCenter, distance: activeProfile.TeleportDistance, attacker.Side)
							: ComputeDesiredGlobalPos(attackerNode, session.LatestTargetCenter, distance: activeProfile.TeleportDistance, attacker.Side));
					session.HasPlannedTeleport = true;
					session.PlannedTeleportGlobalPos = plannedPos;

					RaiseAboveCombatants(room, attackerNode, session);
					GetModelRoot(attackerNode).GlobalPosition = plannedPos;
					string playAnim = GetActivePlayAnim(attackerNode, activeProfile, session);
					attackerNode.SpineAnimation.SetAnimation(playAnim, loop: false);
					GetModelRoot(attackerNode).GlobalPosition = plannedPos;

					Vector2 targetFoot = GetFootPos(attackerNode);
					PlayOneShotLayers(room, targetFoot, vfx.StepTargetArriveB, vfx.StepAnimBack, vfx.StepTargetArriveF, vfx.StepAnimFront, uniformScale);
					PlayAttackPlayVfx(room, targetFoot, activeProfile, session, uniformScale);

					bool needPlayEvent = (!string.IsNullOrWhiteSpace(activeProfile.StepPlayerMoveEvent) && !session.StepPlayerMovePlayed)
					                     || !string.IsNullOrWhiteSpace(activeProfile.DamageEvent);
					if (needPlayEvent)
					{
						TryConnectPlayEvent(attacker, session.LastRequestId);
					}

					if (string.IsNullOrWhiteSpace(activeProfile.DamageEvent))
					{
						session.Impact.Signal(session.LastRequestId);
					}

					session.Teleported = true;
					session.ReadyPlaying = false;
					StartPositionLock(attacker, session.LastRequestId, plannedPos, attackerNode.GetCurrentAnimationLength());
					TryAddIdleLoop(attackerNode);
					StartEndWatcherOnCompleted(attacker, session.LastRequestId);
				}
				catch
				{
				}
			});
		}
		catch
		{
		}
	}

	private static async void StartReadyFallbackByTime(
		Creature attacker,
		int requestId,
		int watchId,
		float readyLen)
	{
		try
		{
			await Cmd.CustomScaledWait(readyLen, readyLen);

			if (!TryGetRoomAndNode(attacker, out NCombatRoom room, out NCreature attackerNode))
			{
				return;
			}

			if (!Sessions.TryGetValue(attacker, out MeleeSession? session) || session == null)
			{
				return;
			}

			if (session.LastRequestId != requestId ||
			    !session.ReadyPlaying || session.ReadyWatchId != watchId || session.Teleported)
			{
				return;
			}

			ChaosTeleportAttackProfile activeProfile = session.Profile ?? ChaosTeleportAttackProfiles.Default;
			float uniformScale = GetChaosEffUniformScale(attackerNode, activeProfile.UniformScaleMultiplier);
			ChaosTeleportAttackVfxSet vfx = activeProfile.Vfx;

			if (!session.StepPlayerMovePlayed)
			{
				Vector2 originFoot = GetFootPos(attackerNode);
				PlayOneShotLayers(room, originFoot, vfx.StepPlayerMoveB, vfx.StepAnimBack, vfx.StepPlayerMoveF, vfx.StepAnimFront, uniformScale);
				session.StepPlayerMovePlayed = true;
			}

			Vector2 plannedPos = session.HasPlannedTeleport
				? session.PlannedTeleportGlobalPos
				: (session.UseFootAnchor
					? ComputeDesiredGlobalPosByFoot(attackerNode, session.LatestTargetCenter, distance: activeProfile.TeleportDistance, attacker.Side)
					: ComputeDesiredGlobalPos(attackerNode, session.LatestTargetCenter, distance: activeProfile.TeleportDistance, attacker.Side));
			session.HasPlannedTeleport = true;
			session.PlannedTeleportGlobalPos = plannedPos;

			RaiseAboveCombatants(room, attackerNode, session);
			GetModelRoot(attackerNode).GlobalPosition = plannedPos;
			string playAnim = GetActivePlayAnim(attackerNode, activeProfile, session);
			attackerNode.SpineAnimation.SetAnimation(playAnim, loop: false);
			GetModelRoot(attackerNode).GlobalPosition = plannedPos;

			Vector2 targetFoot = GetFootPos(attackerNode);
			PlayOneShotLayers(room, targetFoot, vfx.StepTargetArriveB, vfx.StepAnimBack, vfx.StepTargetArriveF, vfx.StepAnimFront, uniformScale);
			PlayAttackPlayVfx(room, targetFoot, activeProfile, session, uniformScale);

			bool needPlayEvent = (!string.IsNullOrWhiteSpace(activeProfile.StepPlayerMoveEvent) && !session.StepPlayerMovePlayed)
			                     || !string.IsNullOrWhiteSpace(activeProfile.DamageEvent);
			if (needPlayEvent)
			{
				TryConnectPlayEvent(attacker, session.LastRequestId);
			}

			if (string.IsNullOrWhiteSpace(activeProfile.DamageEvent))
			{
				session.Impact.Signal(session.LastRequestId);
			}

			session.Teleported = true;
			session.ReadyPlaying = false;
			StartPositionLock(attacker, session.LastRequestId, plannedPos, attackerNode.GetCurrentAnimationLength());
			TryAddIdleLoop(attackerNode);
			StartEndWatcherOnCompleted(attacker, session.LastRequestId);
		}
		catch
		{
		}
	}

	private static async void StartEndWatcher(Creature attacker, int requestId)
	{
		try
		{
			if (!TryGetRoomAndNode(attacker, out _, out NCreature attackerNode))
			{
				return;
			}

			float playLen = Mathf.Max(attackerNode.GetCurrentAnimationLength(), 0.01f);
			await Cmd.CustomScaledWait(playLen, playLen);

			if (!Sessions.TryGetValue(attacker, out MeleeSession? session) || session == null)
			{
				return;
			}

			if (session.LastRequestId != requestId || !session.Teleported)
			{
				return;
			}

			if (!TryGetRoomAndNode(attacker, out NCombatRoom room, out attackerNode))
			{
				YukiVictoryAnimCoordinator.MarkTeleportEnd(attacker);
				return;
			}

			Vector2 playEndFoot = GetFootPos(attackerNode);
			ChaosTeleportAttackProfile activeProfile = session.Profile ?? ChaosTeleportAttackProfiles.Default;
			float uniformScale = GetChaosEffUniformScale(attackerNode, activeProfile.UniformScaleMultiplier);
			PlayReturnVfxAtPlayEnd(room, playEndFoot, activeProfile, uniformScale);

			Vector2 origin = session.OriginGlobalPos;
			DisconnectEvents(session);
			RestoreLayer(attackerNode, session);
			session.Teleported = false;
			session.HasOrigin = false;
			session.HasOriginFoot = false;
			session.OriginFootPos = Vector2.Zero;
			session.ReadyPlaying = false;
			session.TargetSignature = 0;
			session.UseFootAnchor = false;
			session.HasPlannedTeleport = false;
			session.PlannedTeleportGlobalPos = Vector2.Zero;
			session.ReadyTeleportedByEvent = false;
			session.StepPlayerMovePlayed = false;
			session.ActivePlayAnim = "";
			session.ActiveAttackPlayB = "";
			session.ActiveAttackPlayF = "";
			session.PendingDeferredTeleportForRequestId = 0;
			GetModelRoot(attackerNode).GlobalPosition = origin;
			attackerNode.SpineAnimation.SetAnimation(activeProfile.EndAnim, loop: false);
			GetModelRoot(attackerNode).GlobalPosition = origin;
			TryAddIdleLoop(attackerNode);

			Vector2 endFoot = GetFootPos(attackerNode);
			PlayReturnVfxAtOrigin(room, endFoot, activeProfile, uniformScale);
			YukiVictoryAnimCoordinator.MarkTeleportEnd(attacker);
		}
		catch
		{
		}
	}

	private static void StartEndWatcherOnCompleted(Creature attacker, int requestId)
	{
		try
		{
			if (!TryGetRoomAndNode(attacker, out _, out NCreature attackerNode))
			{
				return;
			}

			MegaSprite? spine = attackerNode.Visuals.SpineBody;
			if (spine == null)
			{
				StartEndWatcher(attacker, requestId);
				return;
			}

			ConnectAnimationCompletedOnce(spine, () =>
			{
				try
				{
					if (!Sessions.TryGetValue(attacker, out MeleeSession? session) || session == null)
					{
						return;
					}

					if (session.LastRequestId != requestId || !session.Teleported)
					{
						return;
					}

					if (!TryGetRoomAndNode(attacker, out NCombatRoom room, out attackerNode))
					{
						YukiVictoryAnimCoordinator.MarkTeleportEnd(attacker);
						return;
					}

					ChaosTeleportAttackProfile activeProfile = session.Profile ?? ChaosTeleportAttackProfiles.Default;
					float uniformScale = GetChaosEffUniformScale(attackerNode, activeProfile.UniformScaleMultiplier);

					Vector2 playEndFoot = GetFootPos(attackerNode);
					PlayReturnVfxAtPlayEnd(room, playEndFoot, activeProfile, uniformScale);

					Vector2 origin = session.OriginGlobalPos;
					DisconnectEvents(session);
					RestoreLayer(attackerNode, session);
					session.Teleported = false;
					session.HasOrigin = false;
					session.HasOriginFoot = false;
					session.OriginFootPos = Vector2.Zero;
					session.ReadyPlaying = false;
					session.TargetSignature = 0;
					session.UseFootAnchor = false;
					session.HasPlannedTeleport = false;
					session.PlannedTeleportGlobalPos = Vector2.Zero;
					session.ReadyTeleportedByEvent = false;
					session.StepPlayerMovePlayed = false;
					session.ActivePlayAnim = "";
					session.ActiveAttackPlayB = "";
					session.ActiveAttackPlayF = "";
					session.PendingDeferredTeleportForRequestId = 0;

					GetModelRoot(attackerNode).GlobalPosition = origin;
					attackerNode.SpineAnimation.SetAnimation(activeProfile.EndAnim, loop: false);
					GetModelRoot(attackerNode).GlobalPosition = origin;
					TryAddIdleLoop(attackerNode);

					Vector2 endFoot = GetFootPos(attackerNode);
					PlayReturnVfxAtOrigin(room, endFoot, activeProfile, uniformScale);
					YukiVictoryAnimCoordinator.MarkTeleportEnd(attacker);
				}
				catch
				{
				}
			});
		}
		catch
		{
		}
	}

	private static Task PlayAttackSfxAndWait(Creature creature, float waitTime)
	{
		TryPlayAttackSfx(creature);

		return Cmd.CustomScaledWait(Mathf.Min(waitTime * 0.5f, 0.25f), waitTime);
	}

	private static int BeginRequest(MeleeSession session)
	{
		cznlib.Runtime.CznBenchmarkRuntime.MarkCombatAction();
		session.LastRequestId++;
		DisconnectEvents(session);
		session.ReadyPlaying = false;
		session.Impact.Begin(session.LastRequestId);
		return session.LastRequestId;
	}

	private static void DisconnectEvents(MeleeSession session)
	{
		session.Impact.Cancel();
		DisconnectEvent(ref session.ReadyEmitter, ref session.ReadyEventCb);
		DisconnectEvent(ref session.PlayEmitter, ref session.PlayEventCb);
	}

	private static void DisconnectEvent(ref MegaSprite? emitter, ref Callable callback)
	{
		try
		{
			emitter?.DisconnectAnimationEvent(callback);
		}
		catch (Exception ex)
		{
			WarnOnce("disconnect-animation", $"[{YukiModInfo.ModId}] Animation event disconnect failed: {ex.Message}");
		}
		emitter = null;
		callback = default;
	}

	private static async Task WaitForDamage(MeleeSession session, int requestId, float timeoutSeconds)
	{
		await session.Impact.WaitAsync(requestId, TimeSpan.FromSeconds(Mathf.Max(timeoutSeconds, 0.05f)));
		if (session.LastRequestId == requestId)
			DisconnectFinishedPlayEvent(session, requestId);
	}

	private static void DisconnectFinishedPlayEvent(MeleeSession session, int requestId)
	{
		var profile = session.Profile ?? ChaosTeleportAttackProfiles.Default;
		bool stepDone = string.IsNullOrWhiteSpace(profile.StepPlayerMoveEvent) || session.StepPlayerMovePlayed;
		bool hitDone = string.IsNullOrWhiteSpace(profile.DamageEvent) || !session.Impact.IsPending(requestId);
		if (stepDone && hitDone)
			DisconnectEvent(ref session.PlayEmitter, ref session.PlayEventCb);
	}

	private static void TryConnectPlayEvent(Creature attacker, int requestId)
	{
		try
		{
			if (!TryGetRoomAndNode(attacker, out _, out NCreature attackerNode))
			{
				return;
			}
			MegaSprite? spine = attackerNode.Visuals?.SpineBody;
			if (spine == null)
			{
				return;
			}
			if (!Sessions.TryGetValue(attacker, out MeleeSession? session) || session == null)
			{
				return;
			}
			if (session.LastRequestId != requestId || session.PlayEmitter != null)
			{
				return;
			}

			Callable cb = default;
			cb = Callable.From<GodotObject, GodotObject, GodotObject, GodotObject>((_, __, ___, spineEvent) =>
			{
				try
				{
					if (!Sessions.TryGetValue(attacker, out MeleeSession? s) || s == null)
					{
						return;
					}
					if (s.LastRequestId != requestId)
					{
						return;
					}

					ChaosTeleportAttackProfile p = s.Profile ?? ChaosTeleportAttackProfiles.Default;
					string eventName = "";
					try
					{
						eventName = new MegaEvent(spineEvent).GetData().GetEventName() ?? "";
					}
					catch
					{
					}

					if (!s.StepPlayerMovePlayed && !string.IsNullOrWhiteSpace(p.StepPlayerMoveEvent) && string.Equals(eventName, p.StepPlayerMoveEvent, StringComparison.Ordinal))
					{
						if (TryGetRoomAndNode(attacker, out NCombatRoom room, out NCreature n))
						{
							float us = GetChaosEffUniformScale(n, p.UniformScaleMultiplier);
							Vector2 pos = s.HasOriginFoot ? s.OriginFootPos : GetFootPos(n);
							ChaosTeleportAttackVfxSet vfx = p.Vfx;
							PlayOneShotLayers(room, pos, vfx.StepPlayerMoveB, vfx.StepAnimBack, vfx.StepPlayerMoveF, vfx.StepAnimFront, us);
							s.StepPlayerMovePlayed = true;
						}
					}

					if (!string.IsNullOrWhiteSpace(p.DamageEvent) && string.Equals(eventName, p.DamageEvent, StringComparison.Ordinal))
						s.Impact.Signal(requestId);

					DisconnectFinishedPlayEvent(s, requestId);
				}
				catch
				{
				}
			});

			try
			{
				spine.ConnectAnimationEvent(cb);
				session.PlayEmitter = spine;
				session.PlayEventCb = cb;
			}
			catch
			{
			}
		}
		catch
		{
		}
	}

	private static void TryPlayAttackSfx(Creature creature)
	{
		try
		{
			if (creature.IsPlayer && !creature.IsDead && creature.Player != null)
			{
				SfxCmd.Play(creature.Player.Character.AttackSfx);
			}
		}
		catch
		{
		}
	}

	private static bool TryGetRoomAndNode(Creature attacker, out NCombatRoom room, out NCreature attackerNode)
	{
		room = NCombatRoom.Instance!;
		attackerNode = null!;
		if (room == null)
		{
			return false;
		}

		NCreature? n = room.GetCreatureNode(attacker);
		if (n == null || !GodotObject.IsInstanceValid(n) || !n.HasSpineAnimation)
		{
			return false;
		}
		attackerNode = n;
		return true;
	}

	private static bool HasAnim(NCreature creatureNode, string name)
	{
		try
		{
			MegaSprite? sprite = creatureNode.Visuals.SpineBody;
			return sprite != null && sprite.HasAnimation(name);
		}
		catch
		{
			return false;
		}
	}

	private static bool HasCustomMeleeAnims(NCreature creatureNode, ChaosTeleportAttackProfile profile)
	{
		bool hasReady = HasAnim(creatureNode, profile.ReadyAnim);
		bool hasEnd = HasAnim(creatureNode, profile.EndAnim);
		bool hasPlay = HasAnim(creatureNode, profile.PlayAnim);
		bool hasAltPlay = !string.IsNullOrWhiteSpace(profile.AltPlayAnim) && HasAnim(creatureNode, profile.AltPlayAnim);
		return hasReady && hasEnd && (hasPlay || hasAltPlay);
	}

	private static bool HasU2AttackAnims(NCreature creatureNode)
	{
		return HasAnim(creatureNode, U2ReadyAnim)
		       && HasAnim(creatureNode, U2PlayAnim)
		       && HasAnim(creatureNode, U2EndAnim);
	}

	private static bool HasYukiMeleeVisuals(NCreature creatureNode)
	{
		try
		{
			string scenePath = creatureNode.Visuals?.SceneFilePath ?? "";
			if (scenePath.Contains("YukiMod", StringComparison.OrdinalIgnoreCase)
			    || scenePath.Contains("chaos_yuki", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		catch
		{
		}

		return GetChaosEffMarker(creatureNode) != null;
	}

	private static bool ShouldUseYukiMeleeVisuals(Creature creature)
	{
		try
		{
			if (!TryGetRoomAndNode(creature, out _, out NCreature creatureNode))
			{
				return false;
			}

			return HasYukiMeleeVisuals(creatureNode);
		}
		catch
		{
			return false;
		}
	}

	private static void TryAddIdleLoop(NCreature creatureNode)
	{
		try
		{
			foreach (string anim in new[] { "idle_loop", "b_idle", "idle" })
			{
				if (!HasAnim(creatureNode, anim))
				{
					continue;
				}

				creatureNode.SpineAnimation.AddAnimation(anim, 0f, loop: true);
				return;
			}
		}
		catch
		{
		}
	}

	private static void InitializePlayVariant(NCreature attackerNode, ChaosTeleportAttackProfile profile, MeleeSession session)
	{
		if (!string.IsNullOrWhiteSpace(session.ActivePlayAnim))
		{
			return;
		}

		string primary = profile.PlayAnim ?? "";
		string alt = profile.AltPlayAnim ?? "";

		bool hasPrimary = !string.IsNullOrWhiteSpace(primary) && HasAnim(attackerNode, primary);
		bool hasAlt = !string.IsNullOrWhiteSpace(alt) && HasAnim(attackerNode, alt);

		bool useAlt = false;
		if (hasAlt)
		{
			if (profile.RandomizePlayAnim && hasPrimary)
			{
				useAlt = Rng.Next(2) == 0;
			}
			else if (!hasPrimary)
			{
				useAlt = true;
			}
		}

		session.ActivePlayAnim = useAlt ? alt : primary;
		if (useAlt)
		{
			session.ActiveAttackPlayB = profile.AltAttackPlayB ?? "";
			session.ActiveAttackPlayF = profile.AltAttackPlayF ?? "";
		}
		else
		{
			session.ActiveAttackPlayB = "";
			session.ActiveAttackPlayF = "";
		}
	}

	private static string GetActivePlayAnim(NCreature attackerNode, ChaosTeleportAttackProfile profile, MeleeSession session)
	{
		InitializePlayVariant(attackerNode, profile, session);
		return string.IsNullOrWhiteSpace(session.ActivePlayAnim) ? (profile.PlayAnim ?? "") : session.ActivePlayAnim;
	}

	private static void PlayOneShotLayers(NCombatRoom room, Vector2 pos, string backScene, string backAnim, string frontScene, string frontAnim, float uniformScale)
	{
		Node? back = room.BackCombatVfxContainer;
		Node? front = room.CombatVfxContainer;
		if (back != null)
		{
			ChaosOneShotVfx.PlaySpineOneShot(backScene, backAnim, back, pos, zIndex: null, uniformScale: uniformScale);
		}
		if (front != null)
		{
			ChaosOneShotVfx.PlaySpineOneShot(frontScene, frontAnim, front, pos, zIndex: -1, uniformScale: uniformScale);
		}
	}

	private static void PlayAttackPlayVfx(NCombatRoom room, Vector2 pos, ChaosTeleportAttackProfile profile, MeleeSession session, float uniformScale)
	{
		ChaosTeleportAttackVfxSet vfx = GetActiveVfx(profile, session);
		PlayOneShotAutoLayer(room, pos, vfx.AttackPlayB, vfx.AttackPlayAnim, uniformScale);
		PlayOneShotAutoLayer(room, pos, vfx.AttackPlayF, vfx.AttackPlayAnim, uniformScale);

		if (string.Equals(profile.Id, ChaosTeleportAttackProfiles.Default.Id, StringComparison.Ordinal))
		{
			Node? front = room.CombatVfxContainer;
			if (front != null)
			{
				const string targetScene = "res://YukiMod/ArtWorks/modspine/tscn_point/effect_scenes/yuki/yuki_1057_attack_play_target.tscn";
				const string targetAnim = "animation";
				float deltaDeg = (float)(Rng.NextDouble() * 40.0 - 20.0);
				float deltaRad = Mathf.DegToRad(deltaDeg);
				ChaosOneShotVfx.PlaySpineOneShot(targetScene, targetAnim, front, session.LatestTargetCenter, deltaRad, zIndex: -1, uniformScale: uniformScale);
			}
		}
	}

	private static ChaosTeleportAttackVfxSet GetActiveVfx(ChaosTeleportAttackProfile profile, MeleeSession session)
	{
		ChaosTeleportAttackVfxSet vfx = profile.Vfx;
		if (!string.IsNullOrWhiteSpace(session.ActiveAttackPlayB))
		{
			vfx = vfx with { AttackPlayB = session.ActiveAttackPlayB };
		}
		if (!string.IsNullOrWhiteSpace(session.ActiveAttackPlayF))
		{
			vfx = vfx with { AttackPlayF = session.ActiveAttackPlayF };
		}
		return vfx;
	}

	private static void PlayReturnVfxAtPlayEnd(NCombatRoom room, Vector2 pos, ChaosTeleportAttackProfile profile, float uniformScale)
	{
		ChaosTeleportAttackVfxSet vfx = profile.Vfx;
		if (profile.ReturnVfxTiming == ChaosTeleportReturnVfxTiming.PlayerArriveAtPlayEnd)
		{
			PlayOneShotLayers(room, pos, vfx.StepPlayerArriveB, vfx.StepAnimBack, vfx.StepPlayerArriveF, vfx.StepAnimFront, uniformScale);
			return;
		}

		Node? back = room.BackCombatVfxContainer;
		if (back != null)
		{
			ChaosOneShotVfx.PlaySpineOneShot(vfx.StepTargetMove, vfx.StepAnimBack, back, pos, zIndex: null, uniformScale: uniformScale);
		}
	}

	private static void PlayReturnVfxAtOrigin(NCombatRoom room, Vector2 pos, ChaosTeleportAttackProfile profile, float uniformScale)
	{
		ChaosTeleportAttackVfxSet vfx = profile.Vfx;
		if (profile.ReturnVfxTiming == ChaosTeleportReturnVfxTiming.PlayerArriveAtPlayEnd)
		{
			Node? back = room.BackCombatVfxContainer;
			if (back != null)
			{
				ChaosOneShotVfx.PlaySpineOneShot(vfx.StepTargetMove, vfx.StepAnimBack, back, pos, zIndex: null, uniformScale: uniformScale);
			}
			return;
		}

		PlayOneShotLayers(room, pos, vfx.StepPlayerArriveB, vfx.StepAnimBack, vfx.StepPlayerArriveF, vfx.StepAnimFront, uniformScale);
	}

	private static void PlayOneShotAutoLayer(NCombatRoom room, Vector2 pos, string scenePath, string anim, float uniformScale)
	{
		if (scenePath.EndsWith("_b.tscn", StringComparison.Ordinal))
		{
			Node? back = room.BackCombatVfxContainer;
			if (back != null)
			{
				ChaosOneShotVfx.PlaySpineOneShot(scenePath, anim, back, pos, zIndex: null, uniformScale: uniformScale);
			}
			return;
		}

		if (scenePath.EndsWith("_f.tscn", StringComparison.Ordinal))
		{
			Node? front = room.CombatVfxContainer;
			if (front != null)
			{
				ChaosOneShotVfx.PlaySpineOneShot(scenePath, anim, front, pos, zIndex: -1, uniformScale: uniformScale);
			}
		}
	}

	private static async void StartVanillaTeleportWatcher(Creature attacker, int requestId, float waitTime)
	{
		try
		{
			ChaosTeleportAttackProfile profile;
			try
			{
				if (!Sessions.TryGetValue(attacker, out MeleeSession? s) || s?.Profile == null)
				{
					profile = ChaosTeleportAttackProfiles.Default;
				}
				else
				{
					profile = s.Profile.Value;
				}
			}
			catch
			{
				profile = ChaosTeleportAttackProfiles.Default;
			}

			float t = Mathf.Clamp(waitTime * profile.VanillaTeleportAtRatio, 0.05f, Mathf.Max(0.05f, waitTime - 0.05f));
			await Cmd.CustomScaledWait(t * 0.5f, t);

			if (!Sessions.TryGetValue(attacker, out MeleeSession? session) || session == null)
			{
				return;
			}

			if (session.LastRequestId != requestId || session.Teleported)
			{
				return;
			}

			if (!TryGetRoomAndNode(attacker, out NCombatRoom room, out NCreature attackerNode))
			{
				return;
			}

			Vector2 originFoot = GetFootPos(attackerNode);
			float uniformScale = GetChaosEffUniformScale(attackerNode, profile.UniformScaleMultiplier);
			ChaosTeleportAttackVfxSet vfx = profile.Vfx;
			PlayOneShotLayers(room, originFoot, vfx.StepPlayerMoveB, vfx.StepAnimBack, vfx.StepPlayerMoveF, vfx.StepAnimFront, uniformScale);

			Vector2 pos = session.UseFootAnchor
				? ComputeDesiredGlobalPosByFoot(attackerNode, session.LatestTargetCenter, distance: profile.TeleportDistance, attacker.Side)
				: ComputeDesiredGlobalPos(attackerNode, session.LatestTargetCenter, distance: profile.TeleportDistance, attacker.Side);
			session.HasPlannedTeleport = true;
			session.PlannedTeleportGlobalPos = pos;
			RaiseAboveCombatants(room, attackerNode, session);
			GetModelRoot(attackerNode).GlobalPosition = pos;
			Vector2 targetFoot = GetFootPos(attackerNode);
			PlayOneShotLayers(room, targetFoot, vfx.StepTargetArriveB, vfx.StepAnimBack, vfx.StepTargetArriveF, vfx.StepAnimFront, uniformScale);
				PlayAttackPlayVfx(room, targetFoot, profile, session, uniformScale);

			session.Teleported = true;
			StartPositionLock(attacker, requestId, pos, waitTime);
			StartVanillaEndWatcher(attacker, requestId, waitTime);
		}
		catch
		{
		}
	}

	private static async void StartVanillaEndWatcher(Creature attacker, int requestId, float waitTime)
	{
		try
		{
			float t = Mathf.Max(waitTime, 0.05f);
			await Cmd.CustomScaledWait(t * 0.5f, t);

			if (!Sessions.TryGetValue(attacker, out MeleeSession? session) || session == null)
			{
				return;
			}

			if (session.LastRequestId != requestId || !session.Teleported)
			{
				return;
			}

			if (!TryGetRoomAndNode(attacker, out NCombatRoom room, out NCreature attackerNode))
			{
				YukiVictoryAnimCoordinator.MarkTeleportEnd(attacker);
				return;
			}

			Vector2 playEndFoot = GetFootPos(attackerNode);
			ChaosTeleportAttackProfile profile = session.Profile ?? ChaosTeleportAttackProfiles.Default;
			float uniformScale = GetChaosEffUniformScale(attackerNode, profile.UniformScaleMultiplier);
			PlayReturnVfxAtPlayEnd(room, playEndFoot, profile, uniformScale);

			Vector2 origin = session.OriginGlobalPos;
			RestoreLayer(attackerNode, session);
			session.Teleported = false;
			session.HasOrigin = false;
			session.ReadyPlaying = false;
			session.TargetSignature = 0;
			session.UseFootAnchor = false;
			session.HasPlannedTeleport = false;
			session.PlannedTeleportGlobalPos = Vector2.Zero;
			session.PendingDeferredTeleportForRequestId = 0;

			GetModelRoot(attackerNode).GlobalPosition = origin;
			Vector2 endFoot = GetFootPos(attackerNode);
			PlayReturnVfxAtOrigin(room, endFoot, profile, uniformScale);
			YukiVictoryAnimCoordinator.MarkTeleportEnd(attacker);
		}
		catch
		{
		}
	}

	private static void ConnectAnimationCompletedOnce(MegaSprite sprite, Action action)
	{
		Callable cb = default;
		cb = Callable.From<GodotObject, GodotObject, GodotObject>((_, __, ___) =>
		{
			try
			{
				sprite.DisconnectAnimationCompleted(cb);
			}
			catch
			{
			}

			action();
		});
		try
		{
			sprite.ConnectAnimationCompleted(cb);
		}
		catch
		{
		}
	}

	private static async void StartPositionLock(Creature attacker, int requestId, Vector2 plannedGlobalPos, float seconds)
	{
		try
		{
			if (!Sessions.TryGetValue(attacker, out var session) || !TryGetRoomAndNode(attacker, out _, out var actor))
				return;
			var root = GetModelRoot(actor);
			await CznCombatMotion.HoldPositionAsync(root, plannedGlobalPos, Mathf.Max(seconds, 0.01f),
				() => session.LastRequestId == requestId && session.Teleported && !CombatManager.Instance.IsEnding &&
				      GodotObject.IsInstanceValid(actor) && ReferenceEquals(GetModelRoot(actor), root));
		}
		catch (Exception ex)
		{
			WarnOnce("position-lock", $"[{YukiModInfo.ModId}] Teleport position lock failed: {ex.Message}");
		}
	}

	private static Marker2D? GetChaosEffMarker(NCreature creatureNode)
	{
		try
		{
			Node2D? visualsRoot = creatureNode.Visuals;
			if (visualsRoot == null || !GodotObject.IsInstanceValid(visualsRoot))
			{
				return null;
			}

			Marker2D? marker = visualsRoot.GetNodeOrNull<Marker2D>("ModelRoot/Visuals/ChaosEff");
			if (marker != null && GodotObject.IsInstanceValid(marker))
			{
				return marker;
			}

			marker = visualsRoot.GetNodeOrNull<Marker2D>("%ChaosEff");
			if (marker != null && GodotObject.IsInstanceValid(marker))
			{
				return marker;
			}
		}
		catch
		{
		}

		try
		{
			Marker2D? marker = creatureNode.GetNodeOrNull<Marker2D>("%ChaosEff");
			if (marker != null && GodotObject.IsInstanceValid(marker))
			{
				return marker;
			}
		}
		catch
		{
		}

		return null;
	}

	private static float GetChaosEffUniformScale(NCreature creatureNode, float multiplier)
	{
		float s = 1f;
		try
		{
			Marker2D? chaosEff = GetChaosEffMarker(creatureNode);
			if (chaosEff != null && GodotObject.IsInstanceValid(chaosEff))
			{
				s = Mathf.Abs(chaosEff.GlobalScale.X);
			}
			else if (creatureNode.Visuals != null && GodotObject.IsInstanceValid(creatureNode.Visuals))
			{
				s = Mathf.Abs(creatureNode.Visuals.GlobalScale.X);
			}
		}
		catch
		{
			s = 1f;
		}

		s = Mathf.Max(s, 0.01f);
		return multiplier * s;
	}

	private static void RaiseAboveCombatants(
		NCombatRoom room,
		NCreature attackerNode,
		MeleeSession session)
	{
		try
		{
			Node2D model = GetModelRoot(attackerNode);
			if (!session.HasOriginalLayer)
			{
				session.HasOriginalLayer = true;
				session.OriginalZIndex = model.ZIndex;
				session.OriginalZAsRelative = model.ZAsRelative;
			}

			int highestCombatantZ = attackerNode.ZIndex;
			foreach (NCreature creatureNode in room.CreatureNodes)
			{
				if (ReferenceEquals(creatureNode, attackerNode) ||
				    !GodotObject.IsInstanceValid(creatureNode))
				{
					continue;
				}

				highestCombatantZ = Math.Max(highestCombatantZ, creatureNode.ZIndex);
			}

			model.ZAsRelative = false;
			model.ZIndex = Math.Clamp(highestCombatantZ + 1, -4096, 4096);
		}
		catch
		{
		}
	}

	private static void RestoreLayer(NCreature attackerNode, MeleeSession session)
	{
		if (!session.HasOriginalLayer)
			return;

		try
		{
			Node2D model = GetModelRoot(attackerNode);
			model.ZAsRelative = session.OriginalZAsRelative;
			model.ZIndex = session.OriginalZIndex;
		}
		catch
		{
		}
		finally
		{
			session.HasOriginalLayer = false;
			session.OriginalZIndex = 0;
			session.OriginalZAsRelative = true;
		}
	}

	private static List<Creature> GetAliveTargets(AttackCommand command)
	{
		try
		{
			var method = AccessTools.Method(command.GetType(), "GetPossibleTargets");
			if (method == null)
			{
				return new List<Creature>();
			}
			if (method.Invoke(command, null) is not IReadOnlyList<Creature> list)
			{
				return new List<Creature>();
			}
			return list.Where(c => c != null && c.IsAlive).ToList();
		}
		catch
		{
			return new List<Creature>();
		}
	}

	private static Vector2 GetTargetsCenter(NCombatRoom room, IReadOnlyList<Creature> targets)
	{
		var anchors = new CznTargetAnchors();
		for (int i = 0; i < targets.Count; i++)
		{
			var node = room.GetCreatureNode(targets[i]);
			if (node != null && GodotObject.IsInstanceValid(node))
				anchors.Add(node.VfxSpawnPosition);
		}
		return anchors.Center;
	}

	private static Vector2 GetLeftmostTargetFoot(NCombatRoom room, IReadOnlyList<Creature> targets)
	{
		var anchors = new CznTargetAnchors();
		for (int i = 0; i < targets.Count; i++)
		{
			var foot = GetSingleTargetFoot(room, targets[i]);
			if (foot != Vector2.Zero)
				anchors.Add(foot);
		}
		return anchors.Leftmost;
	}

	private static Vector2 GetSingleTargetFoot(NCombatRoom room, Creature target)
	{
		try
		{
			NCreature? node = room.GetCreatureNode(target);
			if (node == null || !GodotObject.IsInstanceValid(node))
			{
				return Vector2.Zero;
			}
			if (node.Visuals.GetNodeOrNull<Node2D>("ModelRoot") != null)
				return GetFootPos(node);
			FootAnchorCache cache = TargetFootCache.GetOrCreateValue(target);
			float scale = GetVisualScaleX(node);
			if (!cache.Initialized)
			{
				Vector2 dynamicFoot = GetCreatureFootAnchorDynamic(node);
				cache.OffsetAtScale1 = (dynamicFoot - node.GlobalPosition) / scale;
				cache.Initialized = true;
			}
			return node.GlobalPosition + cache.OffsetAtScale1 * scale;
		}
		catch
		{
			return Vector2.Zero;
		}
	}

	private static int GetTargetSignature(IReadOnlyList<Creature> targets)
	{
		unchecked
		{
			int hash = 17;
			for (int i = 0; i < targets.Count; i++)
			{
				hash = hash * 31 + RuntimeHelpers.GetHashCode(targets[i]);
			}
			hash = hash * 31 + targets.Count;
			return hash;
		}
	}

	private static Vector2 ComputeDesiredGlobalPos(NCreature attackerNode, Vector2 targetCenter, float distance, CombatSide side) =>
		Snap(CznCombatMotion.ApproachPosition(GetModelRoot(attackerNode).GlobalPosition, attackerNode.VfxSpawnPosition,
			targetCenter, distance, side == CombatSide.Player));

	private static Vector2 ComputeDesiredGlobalPosByFoot(NCreature attackerNode, Vector2 targetFoot, float distance, CombatSide side) =>
		Snap(CznCombatMotion.ApproachPosition(GetModelRoot(attackerNode).GlobalPosition, GetFootPos(attackerNode),
			targetFoot, distance, side == CombatSide.Player));

	private static float GetVisualScaleX(NCreature node)
	{
		try
		{
			Node2D visuals = node.Visuals;
			if (visuals != null && GodotObject.IsInstanceValid(visuals))
			{
				return Mathf.Max(Mathf.Abs(visuals.Scale.X), 0.01f);
			}
		}
		catch
		{
		}

		return 1f;
	}

	private static Vector2 GetCreatureFootAnchorDynamic(NCreature node)
	{
		try
		{
			Control hitbox = node.Hitbox;
			if (hitbox != null && GodotObject.IsInstanceValid(hitbox))
			{
				Rect2 rect = hitbox.GetGlobalRect();
				return new Vector2(rect.Position.X + rect.Size.X * 0.5f, rect.Position.Y + rect.Size.Y);
			}
		}
		catch
		{
		}

		try
		{
			return node.GlobalPosition;
		}
		catch
		{
			return Vector2.Zero;
		}
	}

	private static Vector2 Snap(Vector2 pos)
	{
		return new Vector2(Mathf.Round(pos.X), Mathf.Round(pos.Y));
	}

	internal static Node2D GetModelRoot(NCreature creatureNode) =>
		creatureNode.Visuals.GetNodeOrNull<Node2D>("ModelRoot") ?? creatureNode.Body;

	private static Vector2 GetFootPos(NCreature creatureNode)
	{
		try
		{
			Marker2D? chaosEff = GetChaosEffMarker(creatureNode);
			if (chaosEff != null && GodotObject.IsInstanceValid(chaosEff))
			{
				return chaosEff.GlobalPosition;
			}

			Node2D? visuals = GetModelRoot(creatureNode);
			if (visuals != null && GodotObject.IsInstanceValid(visuals))
			{
				return visuals.GlobalPosition;
			}
		}
		catch
		{
		}
		return creatureNode.GlobalPosition;
	}

	private static void WarnOnce(string key, string msg)
	{
		lock (Warned)
		{
			if (!Warned.Add(key))
			{
				return;
			}
		}
		Log.Warn(msg);
	}
}
