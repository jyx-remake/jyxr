# 战斗表现配置手册

> **运行前准备**　公开仓库仅提供引擎、测试和示例。下文的原版配置指已接入这些效果的示例环境。请自行准备有权使用的 `mods/jyxr-base/data/` 和配套资源。按需从 [示例目录](examples/) 复制扩展到 `mods/`。运行护体演武前，请先配置防御强化、圣战的光盾和金钟罩的触发动画。两个 Godot 测试都需要 `res://assets/animation/skill/aoyi_jinzhong.tres`。

这份手册供改武学、天赋、装备和状态时查用。在编辑器里用 **⌘F / Ctrl+F** 搜效果名称、编号或英文字段。

## 按想要的效果查找

| 我想做什么 | 打开哪个文件 | 搜索什么 |
| --- | --- | --- |
| 调整全游戏的打击感 | `game-config.json` | [B01～B03](#skills) · `battlePresentation` |
| 单独改一种拳、剑、刀、奇门武功 | `external-skills.json` | 武学 ID，如 `"id": "野球拳"` |
| 只改某一级或某个派生招式 | `external-skills.json`、`internal-skills.json` | 外功的 `levelOverrides` 或内外功的 `formSkills` |
| 调整内功出招、特技、奥义 | `internal-skills.json`、`special-skills.json`、`legend-skills.json` | 技能 ID，奥义还可核对 `startSkill` |
| 改受击、暴击、闪白 | 上述全局或单个技能 | [B01](#b01) · `hit`、`criticalHit` |
| 改蓄力、前冲、原地出招 | 同上 | [B02](#b02) · `attack` |
| 控制群攻动画播几次、播在哪 | 同上 | [B03](#b03) · `impactMode` |
| 让人物移动时留下残影 | `talents.json`、`items.json`、内外功 | [B04](#b04) · `affixes` → `move_afterimage` |
| 给护盾换色，制作染色、发光、粒子、光环等 | `battle-visual-effects.json` | [B05](#b05) · 预设 ID → `effects` |
| 指定谁身上出现这套效果 | `buffs.json`、`talents.json`、`items.json`、内外功 | [挂载方法](#attach) · `affixes` → `battle_visual` |
| 状态获得、解除或每隔几秒闪一次 | `battle-visual-effects.json` | [B05 触发动画](#pulse) · `enter`、`exit`、`interval` |
| 金钟罩判定成功时播放一次金钟 | `talents.json` | [B10](#b10) · `金钟罩` → `hook` → `triggerAnimation` |
| 找可用颜色、试玩方法或排查无效配置 | 本手册 | [色表](#colors) · [试玩和排错](#check) |

**当前范围**　B01～B03 已在原版全局和各武学预留字段。B04、B05、B10 按需添加。原版已有防御强化金盾、圣战冰蓝盾和金钟罩动画。轻功残影、攻击强化气焰、中毒毒雾等可在[增强示例](examples/battle-presentation-style/patches/visuals.patch.json)中查看。B06 招式动作、B07 投射、B08 多段、B09 环境已暂停，当前没有对应的增强配置字段。

## 第一次修改

1. 确认战斗设置里的「增强战斗表现」已开启。调整原版时先关闭「战斗表现增强示例」和依赖它的冰莲扩展，避免补丁覆盖你的参数。
2. 原版数据在 `mods/jyxr-base/data/`。用武学、天赋或状态的 **ID** 找到原对象。一个文件可能有几百个同名字段，不要全文件替换。
3. 一次只改一项。数字和 `null` 不加引号，颜色和模式用英文双引号。对象或数组元素之间保留英文逗号，最后一项不加逗号。JSON 内不要写注释。
4. 保存后重启游戏加载数据。改已有 JSON 不需要重新编译。要在自己的扩展中调整原版定义，请用[MOD 补丁](#patch)，避免复制一整套原版数据。

<a id="skills"></a>
## B01～B03　武学通用模板

**只让野球拳多向前探一点。** 在外功文件搜 `"id": "野球拳"`，找到紧随其后的第一块 `battlePresentation`，将 `lunge` 从 `null` 改成 `28`。以下是该字段里面的完整对象，保留外层字段名。

```json
{
  "attack": {"windup": null, "lunge": 28},
  "hit": {"recoil": null, "flash": null, "seconds": null},
  "criticalHit": {"recoil": null, "flash": null, "seconds": null},
  "impactMode": null
}
```

对相邻目标出拳，人物先收身 5 像素，再前探 28 像素。普通受击和暴击仍用全局设置。把 `28` 改回 `null`，前探就重新跟随全局。

### 选对修改层级

优先级从低到高依次为 **全局 → 武学自身 → 外功对应等级 → 派生招式 → 本次发动的奥义**。只经过本次出招实际用到的层级。每个数字独立继承。

| 写法 | 结果 |
| --- | --- |
| `null`、省略字段、整组写 `{}` | 继续取上级值 |
| `"lunge": 0` | 取消前探，蓄力仍继承 |
| `"flash": 0` | 不提亮，后退仍继承 |
| `"seconds": 0` | 非法。要关闭受击动作，请把对应组的 `recoil` 和 `flash` 都填 0 |

例如野球拳自身前探 28，`levelOverrides` 里 10 级填 36，11 级留空。10 级用 36，11 级回到 28。等级覆盖只匹配该级。要只改「九阳神功.乾卦九阳」，在九阳神功的 `formSkills` 内改该招自己的字段。

<a id="b01"></a>
### B01　受击与暴击

`hit` 控制这一招打中别人时对方的普通受击表现，`criticalHit` 控制这一招造成暴击时的表现。全局与专属配置均未指定的暴击参数，逐项取最终的普通受击参数。

| 参数 | 含义 | 可填范围 | 原版普通 | 原版暴击 |
| --- | --- | --- | --- | --- |
| `recoil` | 受击后退，像素 | 0～36 | 7 | 16 |
| `flash` | 受击提亮强度 | 0～1 | 0.45 | 0.9 |
| `seconds` | 完成后退和复位的总秒数 | 0.05～0.5 | 0.18 | 0.24 |

- 只想轻闪一下，可把 `hit` 改为 `{"recoil":0,"flash":0.25,"seconds":0.12}`。
- 想让暴击更重，可只把 `criticalHit.recoil` 改为 22。这里的点号表示层级，不要新建名为 `criticalHit.recoil` 的字段。
- 只对本次施法者给其他人造成的正生命伤害生效。闪避、零伤害、自伤、持续毒伤不按这一招播放受击增强。后退只移动人物画面，不改变所在格。

<a id="b02"></a>
### B02　蓄力与前冲

| 参数 | 含义 | 可填范围 | 原版全局 |
| --- | --- | --- | --- |
| `attack.windup` | 出手前向后收身 | 0～24 像素 | 5 |
| `attack.lunge` | 攻击瞬间向前探身 | 0～48 像素 | 16 |

可将下列任一对象填入 `attack`。这些是调参建议。

| 想要的手感 | `attack` 的内容 |
| --- | --- |
| 拳掌发力明显 | `{"windup":8,"lunge":24}` |
| 轻快剑招 | `{"windup":2,"lunge":12}` |
| 暗器、治疗原地出手 | `{"windup":0,"lunge":0}` |
| 恢复继承 | `{"windup":null,"lunge":null}` |

距离按横向格数加纵向格数计算。相邻格用完整幅度，距离两格时减半。对自己施法不偏移。动作使用原有攻击动画，修改幅度不会改变出手速度或攻击距离。

<a id="b03"></a>
### B03　特效落点

| `impactMode` | 播放位置 | 适用场景 |
| --- | --- | --- |
| `"cells"` | 范围内每格一次，含空格，去掉棋盘外的格子 | 原版全局，保留剑气、火海的完整形状 |
| `"targets"` | 有效目标所在格，每格一次。没有目标时不播 | 群体治疗、点穴 |
| `"center"` | 实际点选的那格一次 | 集中爆发、落雷 |
| `"caster"` | 施法者脚下一次 | 自身护体、音波 |
| `null` | 跟随上级 | 常规武学 |

十字范围有五格、三个有效目标时，以上四种模式分别播放 5、3、1、1 次。最终闪避的人仍可能属于有效目标。改变落点不会改伤害范围或命中次数，音效仍按一次施法播放。

<a id="attach"></a>
## B04、B05　特效要写在哪一层

`affixes` 是词缀数组，里面可能已有加防、授予天赋、战斗判定等规则。**只追加需要的对象，保留已有条目。** 如果原对象没有这个数组，先增加 `"affixes": []`。取消某个效果时只删除对应词缀。

| 来源 | B04 移动残影 | B05 持续外观 | 写法 |
| --- | --- | --- | --- |
| 天赋、装备 | 支持 | 支持 | 直接往 `affixes` 里追加词缀对象 |
| 外功、内功 | 支持 | 支持 | 在 `affixes` 里用 `effect` 包住词缀，再写等级和装备要求 |
| Buff | 不支持 | 支持 | 直接追加 `battle_visual`，随 Buff 生效和解除 |
| 派生招式、特技、奥义 | 没有此词缀入口 | 没有此词缀入口 | 若已有招式会施加某个 Buff，可在该 Buff 上设置外观，其他来源施加同一 Buff 也会生效 |

装备在 `items.json` 中，认准 `"category": "equipment"`。例如「岳飞的重铠」已有授予金钟罩的词缀，想看天赋发动时的金钟无需再加常驻护盾。想只让一个人物拥有某效果，可给他单独的天赋。改共享天赋会影响所有持有者。

<a id="b04"></a>
## B04　轻功移动残影

**天赋或装备示例**　在「神行百变」的 `affixes` 数组末尾追加这一项。移动时身后出现三道青绿残影。

```json
{
  "type": "move_afterimage",
  "color": "青绿",
  "count": 3,
  "opacity": 0.5,
  "seconds": 0.33,
  "priority": 10
}
```

**内功示例**　练到 10 级并装备该内功才有两道淡蓝残影。用于外功时删掉 `requiresEquippedInternalSkill`，同时去掉上一行末尾的逗号。

```json
{
  "effect": {"type": "move_afterimage", "color": "淡蓝", "count": 2},
  "minimumLevel": 10,
  "requiresEquippedInternalSkill": true
}
```

| 字段 | 默认值 | 用法 |
| --- | --- | --- |
| `color` | 原色 | 原色保留衣服颜色，其他值见[色表](#colors) |
| `count` | 2 | 整数 1～4，越远的一道越淡 |
| `opacity` | 0.5 | 最近一道的不透明度，大于 0 且不超过 1 |
| `seconds` | 0.26 | 最远一道滞后 0.05～0.5 秒，越大拖得越长 |
| `priority` | 0 | 整数，数值大者优先。同值选生效词缀列表中靠后的那条 |

多个残影来源只取一套。身法高不会自动生成残影。走路时观察，转向会清掉上一路段，撤销和瞬移没有残影。想关掉时移除这条词缀，`count` 不能填 0。

<a id="b05"></a>
## B05　人物持续特效与光盾

### 只给原版光盾换色

打开`battle-visual-effects.json`，搜索 `原版.防御强化`，把 `"color": "金"` 改成 `"color": "淡紫"`。所有获得防御强化的角色都会显示淡紫盾。改色不改变防御数值，也不会增加护盾吸收量。

默认情况下「防御强化」是金盾，优先级 10。「圣战」是冰蓝盾，优先级 20。两者同时生效时显示冰蓝盾。圣战先结束且防御强化仍在时，金盾恢复。两种状态的规则照常结算。

### 新做一套效果，只给指定来源使用

**第一步，定义样式。** 在 `battle-visual-effects.json` 最外层的数组里追加下面一个对象。新建文件时需把对象放在一对 `[ ]` 内。ID 在整套已启用 MOD 中必须唯一。

```json
{
  "id": "山庄.寒玉护体",
  "effects": [
    {"type": "光盾", "color": "冰蓝", "size": 1, "opacity": 0.3, "seconds": 3},
    {"type": "呼吸发光", "color": "青", "strength": 0.12, "seconds": 3}
  ]
}
```

**第二步，引用样式。** 下面两种挂法任选一种。只建预设不会自动出现在人物身上。

若要挂在天赋、装备或 Buff 上，在它的 `affixes` 中追加下面这一项。

```json
{"type": "battle_visual", "visualEffect": "山庄.寒玉护体", "priority": 15}
```

若要挂在内功上，在内功的 `affixes` 中追加下面这一项。

```json
{
  "effect": {"type": "battle_visual", "visualEffect": "山庄.寒玉护体", "priority": 15},
  "minimumLevel": 10,
  "requiresEquippedInternalSkill": true
}
```

这套内功装备且达到 10 级后会持续显示。只想在某个状态出现时亮起，就把引用放在对应 Buff 上。卸除、失效后，其他仍然有效的来源会重新参与显示。

### 九种效果速查

每行最后一列都是可以放进预设 `effects` 数组的一个对象。数组至少一项，同一种 `type` 在同一预设里只能出现一次。示例中的强度、大小等数值均可调整。

| 类型 | 作用和参数 | 可复制的对象 |
| --- | --- | --- |
| 人物染色 | `strength` 混色强度，默认 0.25，大于 0 且不超过 1 | `{"type":"人物染色","color":"青","strength":0.15}` |
| 透明 | `opacity` 默认 0.65，大于 0 且不超过 1，越小越透明，残影也会变淡 | `{"type":"透明","opacity":0.55}` |
| 呼吸发光 | `strength` 默认 0.3，大于 0 且不超过 1。周期 `seconds` 默认 2，范围 0.5～10 秒 | `{"type":"呼吸发光","color":"金","strength":0.2,"seconds":2}` |
| 粒子 | 必填 `preset` 和 `color`，详细参数见下表 | `{"type":"粒子","preset":"毒雾","color":"绿","position":"脚底"}` |
| 脚底光环 | `size` 默认 1，范围 0.5～1.1。旋转一圈 `seconds` 默认 4，范围 1～30 秒。默认不透明度 0.8 | `{"type":"脚底光环","color":"金","opacity":0.5,"seconds":5}` |
| 光盾 | `size` 默认 1，范围 0.5～1.3。呼吸周期 `seconds` 默认 2，范围 0.5～10 秒。默认不透明度 0.35 | `{"type":"光盾","color":"冰蓝","size":1,"opacity":0.35,"seconds":3}` |
| 头顶标记 | 必填 `icon`，图标显示在名字左侧。使用图片引用，省略扩展名 | `{"type":"头顶标记","icon":"icon/icon_teji_004"}` |
| 触发动画 | 生效、解除或按秒播放光圈，详见[时机设置](#pulse) | `{"type":"触发动画","color":"金","interval":3}` |
| 自定义场景 | 必填 `scene`，`position` 可选脚底、身体、头顶，默认脚底。需配套资源 | `{"type":"自定义场景","scene":"demo/lotus","position":"脚底"}` |

**显示叠加规则**　各类图层独立比较 `priority`，默认 0，数值大者优先，同值按预设 ID 的序号顺序取较小者。一个角色可以同时有光盾和粒子，但不会同时套两层持续光盾。相同预设重复引用也只显示一次。B05 的 `opacity` 均须大于 0 且不超过 1。

### 粒子参数

| 参数 | 默认值 | 用法 |
| --- | --- | --- |
| `preset` | 必填 | `光点上浮`、`气焰升腾`、`毒雾` |
| `color` | 必填 | 从[色表](#colors)选择 |
| `position` | 身体 | 脚底、身体、头顶 |
| `density` | 12 | 数量，整数 1～32 |
| `size` | 1 | 大小倍数，0.25～2 |
| `opacity` | 0.8 | 粒子不透明度 |
| `speed` | 1 | 速度倍数，0.25～3 |

<a id="pulse"></a>
### 获得、解除、周期播放

```json
{"type":"触发动画","color":"金","enter":true,"exit":true,"seconds":0.6,"interval":3}
```

- `enter` 和 `exit` 默认都是 `true`。首次获得时升起光圈，最后一个来源消失时收起。续期不会重复播放。角色败北、离场或关闭增强时直接清理。
- `seconds` 是单次光圈时长，默认 0.6，范围 0.15～2 秒。`interval` 是重复间隔，省略就不重复。填写时须在 1～60 秒内且大于 `seconds`。等待玩家选招时也会计时，战斗加速会影响播放。
- 只想首次获得时亮一下，写 `{"type":"触发动画","color":"金","exit":false}`。若 `enter` 和 `exit` 都为 `false`，必须提供 `interval`。每个角色同时最多一个这类光圈，已有光圈时跳过当次周期播放。

### 特殊场景资源

图层 `"scene":"demo/lotus"` 对应 `res://assets/battle-effects/demo/lotus.tscn`。写相对路径，省略扩展名。仅复制 JSON 不会生成莲花。试玩需启用「战斗表现增强示例」和「B05 冰莲换色试玩」，后者提供 `lotus.pck`。制作自己的场景请看[接入说明](battle-presentation.md#接入自己的-godot-动画)和[冰莲示例](examples/battle-effect-scene/lotus.tscn)。

<a id="colors"></a>
### B04、B05 颜色表

`白`、`银灰`、`黑`、`淡蓝`、`蓝`、`冰蓝`、`青`、`青绿`、`绿`、`金`、`黄`、`橙`、`淡红`、`红`、`粉`、`淡紫`、`紫`。

中文色名可以加「色」，如 `冰蓝色`。B04 残影另可用 `原色`。B05 想保留衣服本色时去掉「人物染色」图层。这里不接受任意十六进制颜色。

<a id="b10"></a>
## B10　天赋判定通过后播放动画

**判断时机**　如果人物有这个状态就持续带光盾，用 B05 的 `battle_visual`。获得状态时升起一次光圈，用 B05 的中文类型 `触发动画`。只有某次天赋判定通过才播特定动画，用 B10 的 `triggerAnimation`。

打开`talents.json`，搜 `"id": "金钟罩"`。下面是现有 `affixes` 中的整条 Hook，供核对字段位置。原版已有这一条，**不要再追加一遍**。

```json
{
  "type": "hook",
  "timing": "BeforeDamageCalculation",
  "conditions": [
    {"type": "context_unit_role", "role": "target"},
    {"type": "chance", "value": 0.25}
  ],
  "effects": [
    {"type": "modify_damage_context", "field": "target_defence", "op": "more", "delta": 2.0}
  ],
  "triggerAnimation": {"animation": "aoyi_jinzhong", "size": 0.54, "speed": 2},
  "speech": {"lines": ["我扛！", "切换防御姿态！"], "chance": 0.1}
}
```

只调画面时，只改 `triggerAnimation` 里的三个值。它和 `effects`、`speech` 同级。原来的 25% 决定天赋是否发动，台词另有 10% 概率。没有台词也可以出现金钟。去掉 `triggerAnimation` 可关闭该次动画，保留防御规则。

| 字段 | 默认值 | 用法 |
| --- | --- | --- |
| `animation` | 必填 | `res://assets/animation/skill`内的资源 ID，如 `res://assets/animation/skill/aoyi_jinzhong.tres`。省略扩展名，动画库需有不循环的 `default` |
| `size` | 1 | 缩放 0.1～2。人物被遮住时可先略微调小 |
| `speed` | 1 | 速度 0.25～4。原片 1.25 秒，填 2 后常速战斗中播放约 0.625 秒 |

修改这三个值只影响本次播放，不会修改其他奥义引用的动画文件。金钟的金色来自原有贴图。想自由换色的球形护罩请用 B05 的光盾。

**适用边界**　Hook 条件通过、效果执行完后，系统在当前单位身上请求一次动画。同一个单位同一次 Hook 上下文中，同一动画 ID 只取第一条。预览不会请求动画。如果自定义效果内部还会判定内力、免死或反弹是否成功，外层 Hook 无法知道内部结果。现阶段不要用这种方式给「真气护体」「斗转星移」表示必然成功。

<a id="patch"></a>
## 用自己的 MOD 调整原版

已有依赖 `jyxr-base` 的 addon 时，可在它的 `patches/` 下新建 `battle.patch.json`。下面是一份完整补丁，第一项只改野球拳前探，第二项给「轻功大师」追加淡蓝残影。只用一项时删除另一项及分隔逗号。

```json
{
  "format": 2,
  "operations": [
    {
      "op": "merge",
      "target": {"kind": "externalSkill", "id": "野球拳"},
      "value": {"battlePresentation": {"attack": {"lunge": 28}}}
    },
    {
      "op": "append",
      "target": {"kind": "talent", "id": "轻功大师"},
      "path": ["affixes"],
      "values": [{"type": "move_afterimage", "color": "淡蓝"}]
    }
  ]
}
```

`merge` 递归合并对象，数组会整体替换。已有 `affixes` 数组用 `append` 追加。原对象没有这个数组时才用 `merge` 创建。新增特效预设放进自己 MOD 的 `data/battle-visual-effects.json`。详细规则见 [MOD 数据补丁](mod-data-patching.md)。

<a id="check"></a>
## 试玩和排错

| 要看什么 | 操作 |
| --- | --- |
| 原版实际体验 | F5 选择原版，关闭试招场、增强示例和冰莲。进入正常剧情战斗 |
| 单招参数和光盾 | 原版加「战斗表现试招场」，用测试新局。野球拳打身边木头人。施放「武穆兵法」看金盾，用「圣战之药」看冰蓝盾。华山剑法打木人群可观察随机金钟 |
| 残影和发光示例 | 再勾选「战斗表现增强示例」。走两格看残影，对自己用「打鸡血」看气焰和光环。该示例也会覆盖野球拳等参数 |
| 每次都要看到金钟 | 在 Godot .NET 打开[护体演武场景](../src/Game.Godot/Tests/battle_protection_test.tscn)，构建后按 F6。两次攻击依次演示不发动、发动。R 重播，Esc 退出。该场景只加载原版 |

试招场会替换开局，修改练习角色、招式范围和部分消耗。使用测试新局，避免覆盖正式存档。返回主线时关闭它。

| 现象 | 优先检查 |
| --- | --- |
| 保存后完全没有变化 | 确认重启、启用「增强战斗表现」、编辑的是当前加载的 MOD。检查后加载的补丁 |
| 只在某一级或某一招不对 | 检查 `levelOverrides`、`formSkills` 和实际触发的奥义是否另填了数值 |
| 写了 `{}` 仍会前冲 | 空对象继续继承。把 `windup`、`lunge` 都设成 0 |
| 有预设却不显示 | 检查 `visualEffect` 和预设 ID 是否完全一致，词缀所在层、等级、内功装备要求及更高优先级的同类效果 |
| 光盾换色影响了其他角色 | 多处共用了同一预设或同一 Buff。先复制预设并改 ID，再把新引用挂到专属来源 |
| 看不到金钟 | 确认本次防御判定已通过，检查动画 ID、资源和速度。攻击特效可能临时遮挡钟身，可用 F6 复核 |
| JSON 加载报错 | 按报错中的对象 ID 和字段定位。检查引号、逗号、拼写、数值范围、同一预设内的重复类型以及缺少的预设 |

进一步查阅[战斗表现接口与测试](battle-presentation.md)、[Buff 数值规则](buff-effects-guide.md)、[Hook 执行时机](battle-effect-phase-hook-design.md)。
