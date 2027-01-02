# YukiMod 项目概览

## 1. 项目定位

`YukiMod` 是从 `MeiLinMod-sts2` 复制出来的新角色 Mod 项目，当前服务对象是角色 `友纪 / Yuki`。

现阶段它的定位不是“完整角色”，而是：

- 已保留可运行的角色模板骨架
- 已接上 Godot + C# + RitsuLib + Harmony 的基础工程
- 尚未建立完整的角色机制、卡池、遗物池、药水池与最终视觉命名

后续开发应把“模板可运行”逐步推进到“角色可定义、机制可验证、资源可替换、文档可维护”。

## 2. 当前技术栈

- `Godot 4.5.1`
- `C# / .NET 9`
- `RitsuLib`
- `Harmony`

构建产物仍沿用标准双件式结构：

- `YukiMod.dll`：游戏逻辑、角色注册、补丁和代码侧模型
- `YukiMod.pck`：Godot 资源包，包括场景、图片、本地化和动画资源

## 3. 当前目录重点

### 根目录

- `MainFile.cs`
- Mod 初始化入口，负责 RitsuLib 初始化、遥测注册、脚本查找和 Harmony 补丁加载
- `YukiMod.csproj`
  - 构建、依赖、拷贝到游戏目录、Godot 导出流程
- `YukiMod.json`
  - Mod 清单
- `AGENTS.md`
  - 后续 AI 协作的仓库级入口规则

### 代码目录

- `YukiModCode/Character`
  - 角色模型与牌池/遗物池/药水池定义
- `YukiModCode/Cards`
  - 当前有 107 个具体卡牌模型，含衍生牌与遭遇牌
- `YukiModCode/Powers`
  - 当前为空
- `YukiModCode/Relics`
  - 当前为空
- `YukiModCode/Potions`
  - 当前为空
- 其他目录如 `Config`、`Patches`、`Services`、`StanceVfx`
  - 已预留模板结构，但内容仍需按友纪设计逐步落地

### 资源目录

- `YukiMod/scenes`
  - 已有友纪场景骨架和商店场景路径
- `YukiMod/images/cards/chaos_frame` 与 `YukiMod/images/cards/card_effects`
  - 保留源资源供编辑。0.3.0 已移除角色自绘，100 张普通基类和 7 张衍生基类的卡面均由 cznlib 1.6.0 绘制。`YukiRitsuContentRegistration` 按完整 ID 注册，16 个动态场景与静态图共用前置缓存和设置刷新。`GloomyEscape` 保持无色卡池，插画使用 `card.png`。
- `YukiMod/images/charui`
  - 仍保留多张 `meilin` 命名的模板图片
- `YukiMod/localization`
  - 英文文案可读，中文文案目前存在明显编码/占位问题
- `YukiMod/spine`
  - 已有占位动画资源目录

## 4. 代码层已确认现状

### 角色模型

当前 `YukiModCode/Character/YukiMod.cs` 已确认：

- 角色 ID：`YukiMod`
- 性别：`Feminine`
- 名字主色：`#9DD9D2`
- 初始生命：`70`
- 初始卡组：`3` 张 `StrikeYuki`、`5` 张 `DefendYuki`、`1` 张 `压制准备`、`1` 张 `拔刀`
- 初始遗物：`YukiStarterRelic`（月影吊坠），战斗开始时 `凝聚1`

这意味着项目已经能以“占位角色”的方式挂接进角色系统，但还没有真正可玩的内容闭环。

### 视觉与路径

当前角色模型已经绑定：

- 角色图标场景
- 角色立绘场景
- 篝火场景
- 商店角色场景
- 角色选择背景场景

但 `charui` 下仍存在 `character_icon_meilin_name.png`、`char_select_char_meilin.png`、`map_marker_meilin_name.png` 等模板遗留命名。它们目前是可用资源，不应在未规划迁移时被随手重命名。

### 文案状态

- 英文本地化仍是模板语义，例如 “Template character based on MeiLinMod.”
- 中文 `characters.json` 当前存在乱码，不能视为可信文案来源

## 5. 构建与环境约束

`YukiMod.csproj` 当前约束包括：

- Windows 下默认依赖本机 `Slay the Spire 2` 安装目录
- Windows 下 `GodotPath` 固定指向 `E:\SOFT\godot\Godot_v4.5.1-stable_mono_win64/Godot_v4.5.1-stable_mono_win64.exe`
- 此分支只构建 `115`（v0.115.0），要求同级 `../cznlib/cznlib.csproj`。运行时分别安装 `cznlib` 1.6.8（含 `CznLib.SpineCSharp.dll` 和资源包）及 `STS2-RitsuLib` 0.6.26。
- 0.3.9 起，友纪在角色类重写 `GenerateAnimator`，默认、凛、千鹤和外部皮肤继续走原有动画工厂。凛 UG/UX 和千鹤 UG 使用前置的单次演出预加载。工坊皮肤同载复查方法见 `runtime-hook-notes.zh-CN.md`。
- 0.3.6 起，默认瞬移与 U2 在 `TriggerAnim` 通过 `CznAttackContext.CurrentCardAttackFor` 读取当前攻击者的命令。取消角色层的攻击深度计数和状态机改写。保留凛、千鹤的动作委托和同卡自动重放只播首段的规则。
- 0.3.5 起，友纪、凛、千鹤的语音及特效都在播放时调用 `CznAudioMix.GameSfx`，按原版总音量和音效滑块的平方曲线调节，保留共享角色音量。默认语音、UG/UX、进场和胜利分别校准。公共反馈由前置读游戏滑块，角色只传自身倍率。
- 0.3.4 为默认友纪启用前置演出伤害数字。U2 第一段前景目标特效成功且仍在等待命中时，才确认当前单体攻击并去除重复的原版命中与火花。第二段保持表现用途。凛保留 UX 拆分数字，千鹤保留专用镜头。幽暗遭遇的震屏使用前置 `CznCameraShake.PlayImpactAsync`，延时期间切房会取消。
- 0.3.3 为默认友纪、凛、千鹤启用 `CznDamageFeedback.All`，共用玩家受击、双方盾受击和破盾。玩家破盾后仍掉血时两种反馈可同时播放。凛的内置反馈使用皮肤音效音量。敌方无盾命中保留各自攻击演出，外部皮肤默认不接管。
- 0.3.2 按战斗场景注册 `CznNativeFeedback`。默认友纪接治疗、格挡、新增原版状态及免疫，凛只接治疗，千鹤保留专用护盾并接治疗和新增原版状态及免疫。外部皮肤需自行选择接入项。关闭战斗特效或瞬间模式时保留游戏反馈。
- 默认友纪和凛通过 `CznPresentation.PrewarmDashSteps` 预热四段烟尘，在原位移事件调用 `TryPlayDashStepAt`。凛继续使用镜像和皮肤音量。`ChaosTeleportAttackVfxSet` 的旧步伐字段保留供已有外部代码读取，内置动作只预热自己的攻击层。
- 友纪默认 UG/UX 由 `CznCinematicSession.PlayCombatAsync` 驱动，开场同步触发语音与音效，按舞台 `elapsed` 触发一次原卡牌回调。命中前中断时仅在原战斗有效的条件下回退。凛、千鹤和外部皮肤保留原有自定义委托优先级。
- UG/UX 首帧和分帧预热分别使用 `CznCinematicFirstDraw` 和 `CznScenePrewarmer`。`CznOneShotVfxPool` 负责原生 Spine 实例复用、归还代次、解绑、可见性恢复和停止粒子。角色层负责播放时间和触发条件。
- `CznAttackSession` 管理友纪每个角色的请求代次，切房、胜利或换招时旧回调失效。凛按模型管理移动会话，保留局部坐标归位。千鹤按 `NCreature` 独立持有 `CznPresentationLock`、`CznAttackSession`、四类出牌序列和攻击目标。攻击或技能序列只为同一玩家的同类牌延长等待，统一收尾可续接同一玩家的攻击、技能或能力。千鹤 UX 独占镜头，重复进入时由皮肤委托回退普通结算。
- `YukiSkinRegistry` 把友纪、凛、千鹤与外部描述符一起注册为独立角色皮肤。`CznSkins` 按游戏档案读写选择，未选择时默认友纪。缺资源时临时回退，原偏好保留。角色仍负责模型、音效与演出。外部扩展可以继续使用 `YUKIMOD_EXTERNAL_SKINS_V1` 和 `YUKIMOD_SKIN_REGISTER_CALLBACK_V1`。
- `CznCombatMotion` 负责定位与归位，`CznImpactWait` 隔离过期的命中信号。凛用父节点局部坐标归位，千鹤只等当前角色的连续出牌。`CznRuntime` 共享特效场景，角色仍管理 Spine 实例和播放顺序。
- 当前已知原游戏解包参考目录仍为 `E:\DATA\GODOT\MyMod\sts104`，只能作为旧版行为参考；涉及当前 API 时以本机 0.115 游戏目录中的 `data_sts2_windows_x86_64/sts2.dll` 为准
- 构建后会尝试把 `.dll`、`YukiMod.json`、`.pck` 复制或导出到游戏 `mods/YukiMod/`
- 发布资源包排除 `packages`、`tests`、`tools`、`outputs`、`tmp`、`tmpmods` 等开发和分析目录；发布构建可通过 `ModsPath` / `LegacyModsPath` 将产物输出到独立目录。
- `export_presets.cfg` 的 `BasicExport` 使用 `binary_format/architecture="msil"`，避免 Godot/.NET 资源包导出被固定到 Windows x64；`spine_godot_extension.gdextension` 已将 Windows `msil` 导出映射到现有 x86_64 Spine DLL，避免导出阶段出现 `unknown_arch` 警告；macOS 实际运行仍需要对应平台的原生 GDExtension 依赖可用

因此后续凡是涉及“可构建”或“可导出”的任务，都要同时考虑：

- 本机游戏目录是否存在
- Godot 路径是否仍然有效
- 资源导出是否跟代码版本一致
- 如需核对原版能力、遗物、卡牌、动作或 Hook 行为，104 行为仍可先看 `E:\DATA\GODOT\MyMod\sts104`；当前 API 签名以配置的 0.115 游戏目录 `data_sts2_windows_x86_64/sts2.dll` 为准

## 6. 当前已知空缺与风险

- 起始卡组与起始遗物已经有第一版闭环，`月影 / 黑云 / 灵感 / 雪月花` 的首轮机制实现已经接通
- `月影 Token -> 凝聚 -> 初始遗物 -> 月光` 这一条最小纵切片已经接通
- 月影主线的第一批承载牌与能力（如 `盈月`、`满月`、`朔月`、`影月`、`残月`）已经补到仓库，可进入游戏做集中回归
- `雪 / 月 / 花` 现已按卡表接入：不可叠加、两两联动、三件套转化 `居合`
- 当前保留的角色药水实现：`凝聚药水`
- 药水图片目前仍是占位资源，后续需要替换正式美术
- 中文角色文案不可直接使用
- 部分 UI 资源仍是梅玲模板命名
- 当前仓库只有 Windows Spine GDExtension 原生库目录；若要在 macOS 上运行 Spine 动画资源，需要补齐 `macos/libspine_godot.*.framework`
- README 仍停留在“模板说明”层

## 7. 当前推荐推进顺序

建议按以下顺序推进，而不是同时摊大：

1. 先稳定协作规则和项目文档
2. 再确认友纪的角色定位、核心机制与命名边界
3. 然后做一个最小可玩的纵切片
4. 最后逐步清理模板遗留资源并扩内容量

这份文档只描述当前已确认的工程事实，不替代未来的角色设定文档。
