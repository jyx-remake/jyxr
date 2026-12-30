# 战斗运行时架构

## 分层方向

依赖固定为：

```text
Game.Godot battle host
    ├── Game.Application battle use cases ──→ Game.Core battle runtime
    └── Game.Presentation battle UI flow  ──→ Game.Core battle runtime
```

Core 不依赖 Application、Presentation 或 Godot。Application 负责根据 request 建立战斗、结算和 carryover；
Presentation 负责与 UI 引擎无关的交互状态和展示流程；Godot 负责输入、控件、资源和演出适配。

## Core

`BattleEngine` 保留命令入口和战斗时间线，具体职责下沉到：

- `BattleSkillExecutor`：技能计划；
- `BattleEffectExecutor`：统一 Effect 执行；
- 各状态 resolver：伤害、恢复、Buff、资源与成长；
- `BattleHookRunner`：角色与 Buff Hook 的收集、稳定顺序和 Trace；
- `BattleOutcomeEvaluator`：阵营存活结果；
- `BattleUnitSelectorResolver` / `BattleSkillTargeting`：Effect 与技能空间目标；
- `BattleExecutionScope`：Effect 链顺序和递归保护。

每场战斗从当前会话取得 `BattleRuleSet`，依次处理数值与胜负。规则只接收战斗快照、上下文 ID 和只读字段。预览与施放共用消耗和范围解析，伤害估算与实算共用暴击率及技能伤害调整。随机投掷、Hook 顺序、实际扣血和消息提交仍由 Core 管理。技能结果与消息携带同一份起始格、瞄准格记录。

`BattleUnit` 继续直接引用 `CharacterInstance`，战斗成长立即写入角色实例。

`BattleEffectProjectionResolver` 在单场战斗内按单位复用合并后的词缀投影。角色或 Buff 投影被替换时重新合并。每次查询仍按授予顺序检查当前覆盖该单位的范围效果实例，移动、阵法解散或提供者败北都能立即改变结果。伤害、资源值和行动速度仍按当前状态计算。

## 命令与消息

所有改变状态的引擎命令返回 `BattleCommandResult<T>`：

- `Success` 和失败信息；
- 命令业务结果；
- 本次命令产生的单一有序 `BattleMessage` 列表。

消息分为：

- `BattleFact`：伤害、恢复、移动、Buff、成长等已发生事实；
- `BattleCue`：飘字、语音等宿主表现请求；
- `BattleTrace`：Hook 触发与 execution scope 诊断。

`BattleState` 不保存 UI 事件队列，调用方也不能再从 action result 和 state 两处消费事件。

## Application

`BattleService` 是 `GameSession` 的薄门面，对外接收 `SpecialBattleRequest`。内部由：

- `BattleStateFactory` 装配普通、竞技场和珍珑战斗；
- `ProceduralBattleCharacterFactory` 生成随机敌人和难度强化；
- `ZhenlongqijuBattleFactory` 处理珍珑专属内容；
- `BattleSettlementService` 预览并应用奖励；
- `BattleCarryoverService` 回写角色资源并恢复队伍资源。

不保留字符串/数组构建重载或测试专用公开入口。

## Presentation

`Game.Presentation` 是普通 .NET 程序集，只依赖 `Game.Core`。战斗流程包括：

- `BattleFlowStateMachine`：串行分发标准化 UI intent、校验状态转换，并丢弃来源状态已经失效的排队输入；
- 各 `IBattleFlowState`：负责进入/退出、允许的后继状态、当前交互能力、规则操作和后续转换；
- `IBattleFlowContext`：声明规则命令、AI、演出、结算和视图提交所需的宿主能力；
- `IBattleVoiceDirectorFactory` / `IBattleVoiceDirector`：语音冷却、优先级与报招选曲插槽；
- `IBattlePresentationDirectorFactory` / `IBattlePresentationDirector`：纯 .NET 演出时机规划（技能/移动/休息计划）与只读生命周期观察插槽。

这里不引用 Godot 节点、信号、资源或 Tween。普通 .NET 测试直接引用该程序集。

## Godot

`BattleScreen` 保留为场景根脚本和控制器装配点。普通类分别负责：

- `BattleFlowContext`：实现 Presentation 定义的宿主能力，集中适配规则命令、AI、演出、结算和视图提交；
- `BattleBoardController`：被动渲染棋盘单位与目标高亮；
- `BattleActionPanelController`：被动渲染行动按钮、技能和物品/状态面板；
- `BattleEventPresenter`：Fact、Cue 的宿主呈现；Trace 当前保留给按需诊断，不进入玩家表现；
- `BattleSkillPresentationController`：编排技能与移动演出时序，通过 `IBattlePresentationDirector` 获取计划并委派 `IBattleVisualPresenter` 执行；
- `BattleVisualPresenter`（`IBattleVisualPresenterFactory` / `DefaultBattleVisualPresenter`）：Godot 宿主视觉与特效插件插槽，可在不改动核心战斗流程的前提下替换或扩展 2D 特效、奥义过场与 3D 角色表现（见[MOD 运行时代码插件接口](mod-runtime-plugins.md)）；
- `BattleSettingsController`：速度、自动战斗和设置；按钮操作立即影响本场运行态，但只在战斗结束时统一持久化；
- `BattleSettlementController`：carryover、奖励和结束 Task。

战斗设置中的“战场自动行动时隐藏操作栏”默认开启，由用户设置持久化。开启后，底部技能栏、头像和行动按钮共用
`BottomHud` 显示根节点，仅在我方角色手动行动时显示。敌方行动和我方自动战斗时隐藏，切换自动战斗会立即刷新显示。

战斗棋盘尺寸由内容决定。引擎默认 `11×4`，主 MOD 可在 `game-config.json` 配置 `battleGrid`（`{"width": 15, "height": 6}`）或由 addon 通过 `gameConfig` 补丁升级，单场战斗亦可在 `battles.json` 用 `grid` 字段单独覆盖（合法范围为宽 1–32、高 1–20）。内容加载时按最终尺寸校验参战者坐标是否越界。

战斗场景的 `BoardArea` 随视口伸缩。`BattleScreen` 根节点的 Inspector → `Board Margins` 提供场景默认留白，进入战斗时按 [`battleBoardMargins` 配置](mod-data-patching.md#战斗棋盘尺寸) 逐边覆盖。左、右、上相对战斗界面边缘计算，默认分别为 80、24、250 个逻辑像素。下边距相对收起后的头像框上沿计算，默认 0。操作栏展开和隐藏不改变棋盘位置。

`BattleBoardView` 扣除格间距后，按列数和行数分别平分宽度和高度。棋盘按两轴中较小的比例统一缩放，最大为原始大小。人物、姓名、状态条和技能特效共同继承棋盘缩放，保留各自的场景比例。密集站位时人物和姓名可能跨行显示，悬停选格和点击按指针所在的格子判定。阻挡格不能作为施法中心，也不计入技能覆盖格，但不会截断远程攻击。

运行 `res://Tests/arena.tscn` 时附加用户参数 `--check-board-layout` 可验证多种棋盘尺寸的边界、人物缩放、空洞和选格。使用 `--auto-roster --game=<主包目录名> --match=<战斗ID>` 可在隔离存储中自动运行主包里的固定阵容战斗。搭配 `--fixture` 时，主包从 `artifacts/arena/fixtures/<主包目录名>` 读取，避免临时副本参与正式 MOD 扫描。可重复传入 `--expect-summon=<角色定义ID>` 检查每场出现的召唤物节点。附加 `--capture` 可在首个技能特效出现时截取画面，需使用图形模式。

Godot 画面采用动作级提交：`RenderInteraction` 只更新高亮与操作能力，
`CommitBattleStateToView` 才把规则态中的单位、血条、Buff、位置和败北状态提交到棋盘。
技能或移动进入 `PresentingActionState` 时先清除交互高亮，规则可以即时结算；演出完成后再提交最终状态，
避免败北单位在攻击动画结束前消失。玩家与 AI 动作共用同一演出和提交边界。

连播时，单位的显示位置可以短暂重合。格子高亮优先显示行动者，其次显示已到达规则位置的单位，角色节点仍按各自的单位 ID 播放。隐藏自动回合底栏时跳过技能列表和头像重建，重新显示时按当前交互状态刷新。

设置页「自动连播」默认关闭，开启后每场直接进入连播，无需勾选「自动战斗」。战斗右上角「播放」按钮或 R 键只切换本场连播，关闭时按「自动战斗」偏好恢复手动或普通自动。论剑台测试场景将 --continuous 写入隔离设置。手动选格期间开启连播会回退未提交移动并交回时间线重算。

默认连播按集气时序并行演出。规则仍由 `BattleEngine` 顺序结算，`BattlePlaybackQueue` 把相邻行动的 Tick 差换算为 55–320 毫秒的入场间隔，受战斗倍速影响。队列最多保留 8 个移动或主动作，同一角色上次主动作结束后才派发其下一回合。互不相关的交锋同时播放。移动占用起点与路径，技能占用出手者、受影响单位和命中格。围攻者可以提前起手，发射与命中须等冲突解除。棋盘刷新跳过占用中的人物，动作完成后应用对应的单位快照，避免后续回合把人物提前移走或隐藏。

内置连播中普通招式和奥义使用相同的并行调度，起手至命中基准为 0.18 秒，普通招式的命中动画压缩到最多 0.28 秒。命中不冻结人物或棋盘，所有命中格及视觉层完成后释放占用。关闭连播或进入结算时等待已派发动作，退出或读档由 `BattleRuntimeScope` 取消。

战斗选人阶段可预取战场背景。进入战斗后，`BattleScreen` 并行准备背景和单位，背景就绪时检查战斗生命周期再赋给控件。两者都完成后才进入战斗流程。

默认视觉演出通过 `AssetResolver` 在出招时异步请求技能动画库。全屏演出和命中分别在播放前等待所需资源，等待结束后检查战斗生命周期。自定义视觉演出自行管理资源。

「连播奥义特效」默认开启。关闭后，无论自动进入连播还是战斗中临时开启连播，内置演出都跳过奥义插画、全屏动画和命中动画的加载与播放，保留出招动作、招式名、声音和伤害飘字。普通招式和逐招模式不受影响。论剑台可用 `--continuous --no-legend-effects` 验证关闭效果。

开启时，连播与逐招使用相同的奥义插画、全屏动画和命中资源，奥义动画按原有速度播放。连播中全屏演出与战场交锋并行，角色继续移动和出招，结算前等待在播演出结束。逐招模式等待过场结束再出招。未配置全屏动画的奥义沿用战场表现。自定义导演可选择并发策略，详见[MOD 运行时代码插件接口](mod-runtime-plugins.md)。

每场战斗创建独立的 `BattleVoiceDirector`、`IBattlePresentationDirector` 和 `IBattleVisualPresenter`（均由 `GameSession.RuntimeServices` 解析，默认注册内置实现，允许代码插件包装或替换）。奥义在前置演出、普通武功在显示招名时请求报招。战场气泡按实际台词查配音，受击和战败在伤害飘字阶段请求语音。语音不等待播放完成，使用独立于战斗结算的随机数和真实时间。语音优先级、冷却与资源映射见[语音包制作与混音](voice-audio.md)。每场创建新的 `BattleScreen`。可在进入场景树之前或之后调用一次 `Configure`。读档、会话变化或退出时，旧场次的等待被取消，资源按创建的逆序释放。投降在动作安全点结算。

`BattleVisualLayers` 可给已有呈现器叠加角色、弹道、命中或 HUD。先登记消息再启动演出。报招后并行等待弹道和预定命中时间，随后并行执行命中特效与原呈现器，按计划送出飘字。没有弹道层时沿用原计划。所有层都必须在异步恢复后检查场次，并在释放时清理节点和事件。

胜负由 Core evaluator 输出；Core 的平局目前由外层按我方失败处理。演出期间投降会立即登记并锁定后续命令，
但等待当前动作演出完成后再进入失败结算。

### 怒气容量

`game-config.json` 的 `battleRageLimit` 为正整数，默认 6。创建角色和从记录还原角色时读取当前配置，战斗与结算沿用角色的 `RageLimit`。设置怒气时按目标上限截断，特技消耗仍使用实际点数。战场怒气格按比例显示，悬停显示精确点数。
