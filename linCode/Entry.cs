using MegaCrit.Sts2.Core.Logging;
using STS2RitsuLib;
using Logger = MegaCrit.Sts2.Core.Logging.Logger;

namespace lin;

public static class Entry
{
    // SkinId / ResPath 保持为 "lin" / "res://lin"，避免改动 90+ 个场景和 156 套 Spine 的内部资源路径。
    // HostModId 对齐 YukiMod，确保 RitsuLib 数据存储、设置页与本地化全部归属 YukiMod。
    public const string ModId = "lin";
    public const string SkinId = "lin";
    public const string HostModId = YukiMod.MainFile.ModId;
    public const string ResPath = $"res://{ModId}";

    public static Logger Logger { get; } = new(ModId, LogType.Generic);

    private static bool _initialized;

    public static void Initialize()
    {
        if (_initialized)
            return;
        _initialized = true;

        Settings.LinVisualSettings.Register();
        // 常驻钩子只在开关打开时采样/写日志；默认关闭时不产生诊断输出。
        Diagnostics.LinPerformanceDiagnostics.EnsureProcessHook();
        Diagnostics.LinSpineMonitor.EnsureProcessHook();

        // 作为 YukiMod 内置可选皮肤注册（不再使用独立 [ModInitializer] 或重复 Harmony.PatchAll）。
        Characters.LinSkin.RegisterWithYukiMod();

        RitsuLibFramework.SubscribeLifecycle<MainMenuReadyEvent>(_ =>
        {
            if (Characters.LinSkin.IsActiveForYuki())
                Vfx.LinPresentationWarmup.WarmLobby();
        });
        // UG / UX 由 YukiMod 大招牌（ShadowMoon / YueYing / JuHe）直接触发，不再按伤害阈值拦截。
        RitsuLibFramework.SubscribeLifecycle<AttackStartingEvent>(Vfx.LinSingleAttack.OnAttackStarting);
        RitsuLibFramework.SubscribeLifecycle<AttackEndedEvent>(Vfx.LinSingleAttack.OnAttackEnded);
        RitsuLibFramework.SubscribeLifecycle<CardPlayingEvent>(Vfx.LinSingleAttack.OnCardPlaying);
        // 单段群体攻击走 U1 轴（ready 播完后才冲刺）；多段群体攻击走普攻轴。
        RitsuLibFramework.SubscribeLifecycle<AttackStartingEvent>(Vfx.LinU1Attack.OnAttackStarting);
        RitsuLibFramework.SubscribeLifecycle<AttackEndedEvent>(Vfx.LinU1Attack.OnAttackEnded);
        RitsuLibFramework.SubscribeLifecycle<AttackStartingEvent>(Vfx.LinRandomAttack.OnAttackStarting);
        RitsuLibFramework.SubscribeLifecycle<CombatStartingEvent>(Vfx.LinBattleReady.OnCombatStarting);
        RitsuLibFramework.SubscribeLifecycle<CombatVictoryEvent>(Audio.LinAudio.OnCombatVictory);
        RitsuLibFramework.SubscribeLifecycle<CombatStartingEvent>(Characters.LinCombatAnimations.OnCombatStarting);
        RitsuLibFramework.SubscribeLifecycle<CombatVictoryEvent>(Characters.LinCombatAnimations.OnCombatVictory);
        RitsuLibFramework.SubscribeLifecycle<CreatureDiedEvent>(Vfx.LinCollapseOverlay.OnCreatureDied);
        RitsuLibFramework.SubscribeLifecycle<CardPlayingEvent>(Vfx.LinBattleReady.OnCardPlaying);
        RitsuLibFramework.SubscribeLifecycle<CardPlayedEvent>(Vfx.LinSkillVisual.OnCardPlayed);
        RitsuLibFramework.SubscribeLifecycle<CardPlayingEvent>(Vfx.LinU4Buff.OnCardPlaying);
        RitsuLibFramework.SubscribeLifecycle<CardPlayedEvent>(Vfx.LinU4Buff.OnCardPlayed);
        RitsuLibFramework.SubscribeLifecycle<CombatEndedEvent>(Vfx.LinBattleReady.OnCombatEnded);
        Logger.Info("Lin (CZN 1018) initialized as a built-in YukiMod optional skin.");
    }
}
