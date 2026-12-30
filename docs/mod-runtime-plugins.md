# MOD 运行时代码插件接口 · API 3

能用[字段、动作和事件](mod-extensions.md)表达的玩法直接写数据。需要自定义 AI、公式、复杂状态或节点时再加可信 C# 模块。基础包与纯数据扩展无需新增清单项。引擎层次和验收标准见[升级规范](mod-upgrade-standard.md)。

## 从独立工程开始

在有 .NET 10、Python 3 和 Godot C# SDK 的机器上，从解决方案根执行以下命令，目标目录必须尚不存在。

```sh
dotnet build src/Game.Godot/engine-free-rpg.csproj
python3 tools/ModSdk/create.py ../mood-demo
python3 ../mood-demo/build.py
```

[生成器](../tools/ModSdk/create.py)也支持 `--host <宿主构建输出目录>`。生成的项目通过本地 `lib` 引用同版本程序集，不需要引擎源码。更换客户端后重新生成引用并重编译。只分发 `package/mood`，不要打包 `lib`、引擎 DLL、项目文件、用户目录或测试工具。将示例目录复制到**隔离测试数据根**的 `mods/mood`，根目录还需备有 `mods/jyxr-base`。

```sh
dotnet run --project tools/ModCheck -- ../test-root jyxr-base mood
dotnet run --project tools/ModCheck -- ../test-root jyxr-base mood --no-code
```

第一条应按依赖顺序列出各包。第二条演示当前样例必须执行代码时的拒绝诊断。工具检查数据根中带清单的目录，再检查选中的依赖组合、声明、路径和入口 DLL 元数据。它不运行插件，不验证每个依赖、模块构造、资源和实际行为。启动器扫描会跳过格式错误的清单，可用此工具定位。

- [逻辑工程](../tools/ModSdk/template/Mood/Module.cs)使用 [人物字段](../tools/ModSdk/template/package/mood/data/fields/mood.json)、[动作](../tools/ModSdk/template/package/mood/data/actions/raise.json)和[私有配置](../tools/ModSdk/template/package/mood/data/private.json)。示例让目标角色在低于阈值时由 AI 休息，阈值以上选择伤害较高的方案并提高技能伤害。其他角色委托给原 AI。用 `session.Extensions.Run("mood.raise", ExpressionValue.FromString("主角"))` 可把数值从 0 加到 50，改变行为并更新存档计数。实际玩法应由剧情、按钮或订阅触发动作。
- [视觉工程](../tools/ModSdk/template/Visual/Module.cs)额外引用 `engine-free-rpg` 和 `GodotSharp`。示例用金色标记替换我方形象，沿瞄准方向显示一段移动的斩击。自带样例不含模型、录音、材质或专用动画。私有配置中的语音前缀可改成已有资源，播放失败会尝试原语音。动画及音效 ID 为 null 时沿用原计划。
- 正式制作时同步改名清单、程序集、模块、状态和字段 ID，更新依赖、调用方及 `build.py`。不要在内核里判断具体 MOD 名。发布前用干净目录构建，防止旧 DLL 混入。

## 清单、入口和升级

完整字段见[示例清单](../tools/ModSdk/template/package/mood/mod.json)。`assemblies` 只列入口 DLL，路径相对于本包。每包一个可回收加载上下文，按依赖和用户顺序、清单路径顺序、导出类型全名顺序注册。公共非抽象模块须有公开无参构造函数，`ModuleId` 在整批中唯一。

| 可选字段 | 规则 |
| --- | --- |
| `apiVersion` | 代码可用时与客户端版本匹配，入口还会独立核验。建议明确填 3 |
| `requiresCode` | 默认 false。禁止动态加载时跳过可选 DLL，保留数据。设为 true 时要求至少一个可用模块，无代码平台直接拒绝 |
| `capabilities` | 声明可叠加的能力名，采用稳定 ID，例如 `battle.rules`、`battle.ai`、`battle.voice`、`battle.director`、`battle.layers`、`state` |
| `exclusiveCapabilities` | 必须是已声明能力的子集。任一方声明独占时，另一包声明同名能力即冲突。它只校验作者声明，无法约束未声明的代码 |

**从 v1 或 v2 升级**时重新编译所有代码模块，显式实现 `public int ApiVersion => ModModuleApi.CurrentVersion;`。缺省实现保留数字 1，避免旧二进制被误认为 API 3。字段查询改用 `IModFieldReader`，写入移到会话服务。自己构建宿主时从 `host.Services` 取插件服务，传给 `Load` 的父注册表只提供起始服务。每场重新创建界面。旧存档无需手工补写空字段。

`Register` 接收当前包目录、内容仓库、配置及日志。此时尚未发布新会话，PCK 和节点也可能未准备好。只注册工厂、模式和资源。`Register<T>` 仅新增服务，`Replace<T>` 显式替换尚未被修改的引擎默认服务，重复注册、二次替换或覆盖已有装饰器会报冲突。`Decorate<T>` 获取上一个实现，后注册者在外层。要保留其他插件，未处理的行为需转发，包装对象负责释放内层。所有模块完成注册后，`ModRuntimeHost` 封闭服务注册表，运行期不能再添加、替换或装饰服务，也不能追加命令、会话回调或状态定义。用 `RegisterDisposable` 在注册期交出本批次资源，避免重复登记。注册失败会逆序清理候选资源并请求卸载，父服务与旧会话保持原状。静态变量、后台线程、原生资源及自建事件必须由作者解除，外部副作用无法由注册表回滚。

私有 Helper 放在入口 DLL 同目录，不必写进 `assemblies`。多个入口目录同时命中同名依赖会报错。入口、依赖拒绝越界及符号链接。`Game.Core`、`Game.Application`、`Game.Content`、`Game.Expressions`、`Game.Presentation`、`Game.StoryDsl`、`engine-free-rpg`、`GodotSharp` 和 `GodotSharpEditor` 由实际宿主上下文提供，不能用本包副本覆盖。程序集从内存流载入，读取私有文件请从 `context.Mod.ModDirectoryPath` 或 `DataDirectoryPath` 出发。

## API 3 模块组合

服务按依赖加载顺序装配。先替换，再按顺序装饰。注册表的隔离范围是本次加载的包组合。只安装可信 DLL，这些接口并不提供进程级沙箱。

| 服务 | 作用 |
|---|---|
| `IBattleFormula` | `Evades` 和 `CorrectMiss` 位于命中钩子两侧。`Prepare` 生成伤害上下文，伤害钩子执行后由 `Resolve` 计算结果。随机源为空表示预计值，不能消耗随机数。完全替换时实现方需决定如何处理上下文的修正及旧规则。 |
| `BattleActionPolicy` | 对战斗操作按类别、来源、目标、阶段和执行范围判定。返回 false 时宿主拒绝操作并抛出异常。技能与钩子的操作对象仅在当前调用有效。 |
| `CraftRecipeRule` | 接收配方，返回调整后的材料和产物。不得直接扣料或发放奖励。 |
| `CharacterGrowthRules` | 计算逐级经验门槛、经验增益、施招所得人物经验，以及各级属性与可分配点数。 |
| `SkillGrowthRules` | 计算内外功门槛、施招经验、经验增益和等级上限。最终上限受配置的绝对上限约束。 |
| `ResourceGrowthRule` | 给定配置和当前周目，计算角色气血及内力上限。 |
| `RoundStartRule` | 给定当前周目和重开标记，决定新周目编号、初始银两、储物箱及试炼记录继承。 |
| `BattleRewardRule` | 在奖励应用前组合结算数据。 |

```csharp
registry.Replace<IBattleFormula>(new MyFormula(), context.Mod.ModId);
registry.Decorate<RoundStartRule>(previous => (round, restart) =>
    previous(round, restart) with { Silver = 200 }, context.Mod.ModId);
```

创建初始队伍前，宿主使用 `runtimeServices.ResolveConfig(config)` 取得该装载组合的配置。成长规则随会话配置绑定到新建和读档恢复的角色，存档中只保留实际等级、经验和属性。门槛必须为正数，增益结果和可分配点数不能为负。武学跨级计算时使用传入的候选等级，角色和技能在规则返回前仍保留原状态。招式及奥义归到所属武学，同一次施招中已装备的内功最多获得一次经验。

```csharp
registry.Decorate<CharacterGrowthRules>(previous => previous with
{
    Reward = (id, level, baseline) =>
    {
        var reward = previous.Reward(id, level, baseline);
        return reward with { Points = checked(reward.Points + 1) };
    }
}, context.Mod.ModId);
```

`game-config.json` 中的 `equipmentSlots` 定义有序槽位列表。每项填写稳定的 `id` 和 `name`，可选 `optional` 表示无对应内容时隐藏，`refinable` 控制是否可洗练。省略列表沿用默认五槽。显式提供时须包含所有装备引用的槽位。新槽位可直接用 `new EquipmentSlotType("my.mount")`，保存时使用同一字符串。原有枚举常量模式须改用相等比较或对 `slot.Id` 分支。

`context.Transactions.Transfer` 在背包和储物箱之间移动条目。`Exchange` 用一个选中条目换取一种产物，可指定消耗与产出数量。提交前校验条目、容量、数量和实例，完成双侧更新后通知订阅者。

多材料配方用 `context.Transactions.Craft(new CraftRecipe("product", [new("ore", 2), new("wood", 1, ItemContainer.Chest)]))`。材料和产物默认位于背包。按容器和物品 ID 汇总重复材料，只自动消耗堆叠物品，保留带独立属性的装备。提交前按净变化检查箱容量和数量上限，缺料时返回 `MissingMaterials`，不扣料、不发布事件。提示文字应使用返回值中的 `Recipe`，以反映模块调整后的配方。

## 会话与存档

`OnSessionCreated` 在每个新会话建立时执行，回调返回需要释放的订阅。回调参数 `ModSessionContext` 提供 `Events`、`Extensions` 与 `States`。`Events.Subscribe<T>` 和 `SubscribeAll` 只接收实现 `IModSessionEvent` 的通知，不能发布宿主事件。自动存档请求包含运行态与检查点，只有宿主可以订阅。绑定失败时，本次已返回的订阅按逆序释放。读档替换状态，服务及订阅继续工作。不要缓存上次读档的状态对象。

- 声明式字段先定义再使用。单字段用 `Set/Add/ResetField`，批量用 `Apply(params FieldEdit[])`，传 null 值表示恢复默认。`Run` 运行已注册动作。批次校验失败不发布部分变化。
- 结构化 JSON 用 `RegisterState(new ModStateSchema(id, version, validate, migrate))`。ID 以本 MOD ID 和点号开头，版本为正整数。`States` 仅能读写由当前包注册的文档，按注册归属精确匹配，即使两个包 ID 互为前缀也不共享权限。`States.Read` 未写过返回 null，`Write` 复制并验证文档后替换。字段批次与 JSON 写入分别提交。
- `migrate(oldVersion, oldData)` 必须返回**当前版本的完整文档**，迁移和校验应为纯函数。新版本档案、缺失迁移或验证失败会拒绝加载，保留当前状态。停用包记录随存档保留。仅保存稳定 ID 和数据。测试见[状态回归](../tests/Game.Tests/ModStateTests.cs)。

## 自定义剧情命令、通用交互与受控服务

`InventoryService.AddEquipmentInstance(equipment, extraAffixes, instanceData)` 可在生成时写入不可变的实例字符串数据。非空值会保留独立实例，清空词条后仍可随储物箱跨周目携带。插件应使用带版本的格式，并在读取时验证内容。

在 `Register` 中调用 `registry.RegisterStoryCommands(context => new MyCommands(context))`，扫描标记 `[StoryCommand("name", "alias")]` 的同步或异步方法（参数绑定规则与[引擎扩展附录](game-dsl-v3.md#引擎扩展附录)一致，末尾可声明不计入 DSL 参数数的 `CancellationToken`，不可覆盖引擎内置命令或与其他插件重名）：

- `ModStoryCommandContext` 不再公开会话和宿主。使用 `Query` 查询内容、当前周目、物品、离队成员和剧情标记。用 `TryGetExecutionTargetCharacter` 读取道具执行目标。通过 `Interaction` 调用 `IModInteraction`，异步等待后检查 `IsCurrent`。每次执行命令时绑定当时的状态，命令结束后撤销访问。请勿缓存服务或角色引用。
- 跨异步等待必须校验仍属于原状态；`ModStoryCommandContext` 已封装带状态一致性与候选合法性校验的交互辅助方法：`DialogueAsync`、`SelectOptionAsync`（动态选项列表，支持取消）、`SelectPartyMemberAsync`（队伍成员选择）、`SelectInventoryEntryAsync` / `SelectInventoryEntryFromAsync`（按条件过滤的背包或容器条目选择）、`PromptTextAsync` 与 `PromptIntegerAsync`（文本与范围整数输入）。上述交互统一走 `IRuntimeHost` 契约，不在插件中耦合具体 UI 面板。
- 储物箱受控读写通过 `context.Chest`（`GetItemCount`、`GetEntries`、`AddItem`、`RemoveItem`、`RemoveEntry`、`Deposit`、`DepositItem`、`Withdraw`、`WithdrawItem`），自动校验可存入类型、容量上限并发布事件。`ExchangeStackItem(sourceId, rewardId)` 在箱内一换一，仅消耗堆叠条目，成功后发布一次变更。
- 装备实例附加词条编辑通过 `context.Affixes`（`GetExtraAffixes`、`GetExtraAffixGroups`、`SetExtraAffixes`、`AppendExtraAffixes`、`ReplaceExtraAffixGroupAt`、`RemoveExtraAffixGroupAt`、`SetEquippedExtraAffixes`），自动校验词条目标定义、处理堆叠白装与独立实例的双向转换及穿戴中角色属性快照刷新。

## 战斗规则

使用 `battle.effects` 注册 Hook 或技能效果时，基础参数（如字符串、整数或 `JsonElement`）可直接绑定。
插件自己定义的参数类型应覆盖 `ParseParameters(JsonElement)`，直接读取字段构造参数，避免全局反序列化缓存持有程序集。
引擎校验公开属性和类型上的验证特性，再调用处理器的 `Validate`。操作接口见[战斗 Effect 与 Phase Hook](battle-effect-phase-hook-design.md)。

射程、伤害和暴击规则都可读取当前技能信息。伤害规则中的 `LivingAllyCount` 排除自己；
`CriticalDamageShare` 在实战取 0 或 1，预览时为暴击部分占期望伤害的比例。

射程回调的 `BattleRuleInput` 提供当前技能的 `SkillName`、`WeaponType` 和 `ContentId`。在回调内通过 `BattleFighter.HasTalent`、`BuffLevel` 查询有效天赋和实时状态，缺失或过期的 Buff 返回 0。不要跨回调保留战斗单位。

含代码的组合用 `ModRuntimeHost.LoadWithContent` 启动。在回调中将传入的注册表赋给 `JsonContentLoader.BattleEffects`，再装载内容。模块先通过 `IModModule.RegisterBattleEffects` 注册 Hook 或技能处理器，注册名自动加上包 ID 和点号。内容绑定前封闭注册表，全部校验通过后才调用常规 `Register`。同一组合中的重复 ID 会报错。卸载时一并释放组合的宿主、内容和会话，避免已绑定的处理器继续引用插件。

`IBattleAgentFactory` 在每场创建 AI，`Decide` 只返回计划。Core 校验命令、消耗资源、应用命中与伤害、产生消息。使用 `BattleRuleSet.Then` 追加纯规则，后一步看到前一步的值。下例放在模块的 `Register` 方法中。

```csharp
registry.Decorate<BattleRuleSet>(previous => previous.Then(context.Mod.ModId,
    input => input.Kind == BattleRuleValue.MpCost && input.ContentId == "sample.skill"
        ? Math.Floor(input.Value / 2) : input.Value), context.Mod.ModId);
```

输入包含战斗 ID、行动序号、规则设置、字段、来源和目标的数值快照，以及适用时的技能或 Buff ID。结算项没有来源和目标。未处理时返回 `input.Value`。回调可能在预览中调用多次，禁止写状态或自行消耗随机数。异常、非有限数、越界值和整数项的小数会记录警告并沿用上一步结果。

| 规则 | 可返回范围与阶段 |
| --- | --- |
| `ActionSpeed`、`Movement` | 速度 0.1–100，移动力整数 0–64。眩晕停动、禁止移动等硬限制优先 |
| `CastRange`、`ImpactRange` | 整数 0–64，瞄准、AI 和施放共用范围入口 |
| `MpCost` | 整数 0–1,000,000，消耗 Hook 之后，预览和施放共用 |
| `Evasion`、`Accuracy`、`CriticalChance` | 0–1。先判闪避，未命中时才尝试命中修正。暴击率同时影响估算和实算 |
| `SkillDamage` | 整数 0–10,000,000，普通技能伤害计算后、友伤倍率及最终落血前。估算不承诺等于随机实伤 |
| `BuffDuration` | 整数 1–10,000，抵抗后、应用 Hook 前 |
| `VictoryExperience`、`VictorySilver` | 整数 0–1,000,000，普通战斗人均经验与银两。特殊奖励仍走原有结算 |
| `Then(..., victory: ...)` | 可返回当前判定、平局或已有队伍获胜。不可把已结束的战斗重新打开，投降优先 |

自定义技能效果与 Hook 时序沿用[效果设计](battle-effect-phase-hook-design.md)。规则接口不提供替换整套时间线或任意改写命令日志的能力。用例见[战斗规则测试](../tests/Game.Tests/Battle/ModBattleRuleTests.cs)。

## 语音、演出与独立视觉层

- `IBattleVoiceDirectorFactory` 管理报招、台词与受击语音。`IBattlePresentationDirectorFactory` 规划招名、命中、飘字、移动与休息，可指定动画、声音、奥义过场及是否允许命中尾效跨动作叠播（`BattleSkillPresentationPlan.OverlapImpactTail`，默认 `false`）。`BattlePresentationDirectorCreationContext` 和 `BattleVisualPresenterContext` 提供可选 `GetAutomation` 读取当前 `BattleAutomation(AutoBattle, Continuous)`；`IBattlePresentationDirector`、`IBattleVisualPresenter` 和 `IBattleVisualLayer` 均提供可选默认接口方法 `OnAutomationChanged` / `AutomationChanged` 接收播放模式切换通知。宿主每场调用一次导演的 `CreatePlaybackQueue()`。内置导演返回 BattlePlaybackQueue，插件可返回自己的 IBattlePlaybackQueue 控制连播节奏、占用和冲突顺序。直接实现导演接口默认返回 null，按逐招顺序播放。队列应在主线程登记占用，执行移动或命中前等待 contact，响应战斗取消，切出连播和结算时通过 DrainAsync 等待全部任务。并发时不同人物的回调可以交错，视觉层应返回覆盖自身演出全程的任务，并使用本次施法的命中格与消息。默认呈现器按 `CompactImpact` 压缩命中动画。并发连播中 `ShowLegendOverlay` 沿用原有奥义演出，宿主跟踪其完成任务，允许战场同时推进。显式开启 `OverlapImpactTail` 时先等队列清空，再执行单招计划。它们的契约位于 `Game.Presentation`，插件入口还要引用 `Game.Application`。计划时间单位为秒，范围 0–30，命中不能早于招名。空计划或非法时间回退内置值。
- `IBattleVisualPresenterFactory` 控制整体呈现。只想追加角色、HUD、弹道、命中特效时，装饰 `BattleVisualLayers` 并为各层调用 `Add`。各层有独立实例，按注册顺序接收通知，逆序释放。`ProjectileAsync` 在报招后开始，弹道完成且到达计划命中时刻才触发 `ImpactAsync`。命中特效与主呈现器并行，不负责扣血。
- `BattleSkillCastInfo.SourcePosition/TargetPosition` 记录施放前的起点和实际瞄准格。仅从技能定义构造时可为空。`Impacts` 是覆盖格，首格不能代替瞄准格。通过 `Board.GetCellCenter` 换算坐标，在 `EffectLayer` 挂载特效。
- `UnitsCommitted` 时可用 `TryGetUnitView` 访问 `CharacterSprite`，保留内置血条、气泡与移动。3D 可以在这里接入自己的渲染结果，SDK 只演示节点挂接。自定义资源按[资源约定](mod-data-patching.md)提供。
- 一场只配置一次。`BattleInstanceId` 标识场次，跨等待使用 `CancellationToken` 并复查 `IsCurrent()`。宿主等待演出上限为 120 秒，超时取消场次。`Dispose` 中退订、恢复被隐藏的精灵、释放自建节点，不能依赖一定收到 `Ended`。线程阻塞或无视取消的代码无法由宿主强制停止。

## 平台与信任边界

代码 MOD 拥有完整进程权限，只加载可信包。Android 的内存流加载和 ExportRelease 保留宿主程序集有助于动态加载，私有依赖、反射和平台 API 仍需导出后在目标设备验证。iOS 关闭动态加载。依赖 DLL 才能正确结算或读档的包应设置 `requiresCode: true`。插件批次可以清理和重建，已经挂载的 PCK、旧地图及其他全局资源不保证能撤回，切换资源包请重启客户端。

### 胜利奖励

API 3 可用 `registry.Decorate<BattleRewardRule>` 扩展战斗胜利预览。先用相同战斗 ID、随机源和结算值调用一次前序规则，再返回含额外奖励的新结算记录。普通战斗和珍珑棋局都在生成各自的掉落后调用此规则。规则不得直接发放物品或修改会话，奖励由宿主在确认结算时统一应用。
