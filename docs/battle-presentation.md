# 战斗表现开发与 MOD 接口

> **运行前准备**　公开仓库仅提供引擎、测试和示例。下文的原版配置指已接入这些效果的示例环境。请自行准备有权使用的 `mods/jyxr-base/data/` 和配套资源。按需从 [示例目录](examples/) 复制扩展到 `mods/`。运行护体演武前，请先配置防御强化、圣战的光盾和金钟罩的触发动画。两个 Godot 测试都需要 `res://assets/animation/skill/aoyi_jinzhong.tres`。

直接改 JSON 时可先查[战斗表现配置手册](battle-effects-guide.md)，按效果名称找到文件、参数范围和可复制的示例。

作者可以用武功数据安排出手、落点和挨打动作，也可以用词缀给个别角色加轻功残影或持续特效。内置效果无需重画角色或制作 PCK。另有可选的自定义场景接口。以下字段需要包含本功能的客户端。旧客户端严格检查未知字段，请勿把实验补丁安装到旧版。

## 先试一拳，再试一招群攻

**单独看光盾、金钟罩**　原版已配置这两项，战斗设置中打开「增强战斗表现」即可。要快速试玩，选择 `jyxr-base` 和「战斗表现试招场」新开局。向自己施放「武穆兵法」看金盾，再用「圣战之药」看冰蓝盾。用华山剑法打木人群，每次进入伤害计算的木头人各按原有 25% 概率发动金钟罩。开关增强不会改变天赋效果。试招场给主角追加兵法和一份药、免除兵法的怒气消耗，并给木头人追加天赋。回到正常剧情时关闭试招场。

要一起比较攻击动作和其他特效，使用下列两项扩展。请先从示例目录复制这两个扩展。启动器中勾选两项，点「启动!」→「启程」→「出战」。用独立测试目录新开一局，关闭自动战斗和加速。结束后回到主菜单，可以再试一次。

| 示例扩展 | 用途 |
| --- | --- |
| [战斗表现试招场](examples/battle-presentation-demo/mod.json) | [练习配置](examples/battle-presentation-demo/patches/arena.patch.json)把开局换成三名木头人，给主角加「轻功大师」，调整属性、武功和两招的范围。该天赋本身能无视敌方阵型阻碍。只在练习时开启，不用正式存档。 |
| [战斗表现增强示例](examples/battle-presentation-style/mod.json) | [表现配置](examples/battle-presentation-style/patches/visuals.patch.json)只设置动作和特效。关掉这一项，保留试招场，重新启动即可比较同一招。 |

开场点「移动」，向左走两格。小虾米身后会出现两道淡蓝残影，停步时淡出。再点「移动」撤回原位，撤销过程没有残影。

接着选野球拳，点主角正右边紧挨着的木头人。观察拳头打出去的瞬间，人物收身 8 像素，再向前探 24 像素。对方普通受击退 7 像素，暴击退 16 像素。暴击沿用原有判定，练习不保证触发。看影子和血条就能分清人物是在做动作还是换格。

再试华山剑法和太极拳。练习时两招共用十字五格，正右、右上和右侧第二格各有一个木头人。华山剑法始终播满十字五格，包括主角脚下和下方空格，保留完整剑气形状。太极拳单独配置为在选中格集中爆发一次。三人各自结算，闪避者没有后退。最后用「打鸡血」点自己，光环留在脚下。

调参时先改一项。例如把野球拳的 `lunge` 从 24 降到 12，重启后看拳头和特效接触是否更自然。想把表现带回自己的 MOD，只取表现配置中需要的操作，核对武功 ID，不要带上练习配置。

## 直接调整原版武学

`game-config.json` 中的 `battlePresentation` 控制默认表现。蓄力 5 像素，前探 16 像素。普通受击后退 7 像素，提亮 0.45，持续 0.18 秒。暴击后退 16 像素，提亮 0.9，持续 0.24 秒。落点为 `cells`。

在`external-skills.json`、`internal-skills.json`、`special-skills.json`或`legend-skills.json`中搜索武学 ID。该对象内的 `battlePresentation` 默认全为 `null`。只调某个招式时，找到 `formSkills` 中该招自己的模块。只调某一级时，改外功 `levelOverrides` 中对应等级的模块。

例如要让野球拳近身前探 28 像素，只把它的 `lunge` 改成 28，其他位置不动。以下是修改后的 `battlePresentation` 对象内容。

```json
{
  "attack": {"windup": null, "lunge": 28},
  "hit": {"recoil": null, "flash": null, "seconds": null},
  "criticalHit": {"recoil": null, "flash": null, "seconds": null},
  "impactMode": null
}
```

改回 `null` 即恢复继承。保存 JSON 后重启游戏即可，无须重新编译。验证原版参数时关闭「战斗表现增强示例」，它的补丁会覆盖全局和部分武学的参数。只勾选「战斗表现试招场」也能在木人阵检查原版打击感。

## 给自己的 MOD 加表现

在依赖 jyxr-base 的 addon 内创建 `patches/battle.patch.json`。下例为所有武功设置统一的普通受击和暴击表现，给野球拳单独加前探，并让苍松迎客在整个招式范围内播放特效。其他游戏换成自己的武功 ID 即可。

```json
{
  "format": 2,
  "operations": [
    {
      "op": "merge", "target": {"kind": "gameConfig"},
      "value": {"battlePresentation": {
        "hit": {"recoil": 6, "flash": 0.45, "seconds": 0.16},
        "criticalHit": {"recoil": 14, "flash": 0.9, "seconds": 0.24}
      }}
    },
    {
      "op": "merge", "target": {"kind": "externalSkill", "id": "野球拳"},
      "value": {"battlePresentation": {"attack": {"windup": 6, "lunge": 19}}}
    },
    {
      "op": "merge", "target": {"kind": "externalSkill", "id": "华山剑法"},
      "path": ["formSkills", {"id": "华山剑法.苍松迎客"}],
      "value": {"battlePresentation": {"impactMode": "cells"}}
    }
  ]
}
```

只想改一招就只保留对应的操作。想让拳法和剑法共用受击力度，只写第一条。想让某一招普通受击没有后退但仍然亮一下，给它写 `"hit": {"recoil": 0, "flash": 0.3}`。玩家可以在战斗设置关闭「增强战斗表现」，统一停用技能增强、移动残影和人物持续特效。

## 技能接口约定

| 功能 | 字段 | 单位与取值 |
| --- | --- | --- |
| B01 普通受击 | `hit` | `recoil` 后退 0～36，`flash` 提亮 0～1，`seconds` 总时长 0.05～0.5 秒，默认 0.16 |
| B01 暴击 | `criticalHit` | 与 hit 同结构，所有层都未指定的单个参数取最终的 hit 对应值 |
| B02 攻击发力 | `attack` | `windup` 反向蓄力 0～24，`lunge` 前探 0～48 |
| B03 落点 | `impactMode` | `cells`、`targets`、`center`、`caster`，默认 cells |

距离按棋盘局部像素计算，格心间距 150。所有层都没填时，幅度为 0，受击时长为 0.16 秒。持续时间按游戏时间计算，跟随战斗加速。越界或未知配置在装配时拒绝。

**每个数值独立继承**。缺少字段、`null` 或空对象 `{}` 都保留上层值。显式填 0 会关闭对应幅度，`seconds` 不能为 0。要完全关闭普通和暴击受击增强，分别把 `hit` 和 `criticalHit` 的 `recoil`、`flash` 设为 0。旧配置中用于关闭动作的空对象也需改为显式零值。多个 addon 对同一对象的修改先按[补丁规则](mod-data-patching.md)合并，再按下列顺序逐字段取值，越靠后优先级越高。

1. 主 MOD 的 `data/game-config.json` 或 addon 的 gameConfig 补丁。
2. 外功、内功或特技定义。外功精确匹配等级的 `levelOverrides` 再覆盖。没有稳定 ID 的等级数组要保留已有条目。
3. 外功、内功的派生招式 `formSkills`。
4. 本次实际触发的奥义定义。只影响其出招段，原有奥义开场、音效和命中特效资源引用规则不变。

### B01　受击与暴击

沿用现有伤害反馈时点。只对本次施法者造成的正生命伤害增加反馈，跟随实际承伤人。自伤、零伤害、技能外的持续伤害、其他人反伤保持原有表现。方向从来源指向受击者，缺方向时只提亮。只移动人物动画层，影子、名字、气泡、血条、交互和棋格不动。连续受击重新从原点播放，不累计位移，也不拆分伤害。提亮随时间衰减，深色素材效果会较弱。

### B02　攻击蓄力和前探

沿用角色原有 attack。向选中格反向收身，约 0.8 秒时向前发力，之后复位。相邻格使用全幅，距离更远时减弱。对自己施法不偏移。要让辅助或远程技能原地出招，可写 `"attack": {"windup": 0, "lunge": 0}`。收势不延长回合，移动、换模型、败北或离场时清理残留。

### B03　特效落点

范围招式默认逐格播放，即使没有敌人也保留完整形状。只有作者明确需要让特效跟随目标时才选 `targets`，不建议把它设为全局默认值。

| 模式 | 放在哪里 | 适合 |
| --- | --- | --- |
| cells | 保留裁边后的每个影响格，包括空格 | 火海、阵地 |
| targets | 规则已选出的有效目标所在格，每格一次。没有目标时不播落点动画 | 点穴、群体治疗 |
| center | 玩家或 AI 实际选中的格子一次，非范围平均坐标 | 爆发、落雷 |
| caster | 施法者所在格一次 | 护体、音波 |

有效目标包含被选中但最终闪避的单位，与最后实际扣血的人可能不同。音效仍按一次施法播放。没有落点时不会等待一段看不见的动画。模式不修改技能范围、命中、伤害、耗蓝、冷却、AI 决策或存档。

## B04　轻功残影

默认所有人正常走路。残影只跟随当前生效的 `move_afterimage` 词缀，独立于技能的 `battlePresentation`。身法再高也不会自动开启。想给已有的「轻功大师」增加两道淡蓝色残影，可以在 addon 的 `patches/steps.patch.json` 中写入下面的补丁。换成自创天赋时修改目标 ID 即可。

```json
{
  "format": 2,
  "operations": [
    {
      "op": "append", "target": {"kind": "talent", "id": "轻功大师"},
      "path": ["affixes"],
      "values": [{"type": "move_afterimage", "color": "淡蓝"}]
    }
  ]
}
```

这条补丁会保留原天赋效果，适用于所有拥有该天赋的角色。只想给某一个人用，可以新建一个专属天赋，在它的 `affixes` 数组中放入 `{"type":"move_afterimage"}`，只把这个天赋授予指定角色。已有天赋或装备没有 `affixes` 数组时，用 `merge` 添加数组，已有数组用 `append` 追加。

| 字段 | 省略时 | 如何调整 |
| --- | --- | --- |
| `color` | 原色 | 直接写中文，淡蓝和淡蓝色都可以。原色保留衣服颜色，白色会把人物染白 |
| `count` | 2 | 1～4 道，越远越淡 |
| `opacity` | 0.5 | 最近一道的不透明度，大于 0 且不超过 1 |
| `seconds` | 0.26 | 最远一道最多滞后 0.05～0.5 秒，值越大拖得越长。跟随战斗加速 |
| `priority` | 0 | 整数，数值高的生效，同值取角色生效词缀列表中靠后的那条。只选一套，数量不叠加 |

可用颜色有 **原色、白、银灰、黑、淡蓝、蓝、冰蓝、青、青绿、绿、金、黄、橙、淡红、红、粉、淡紫、紫**。颜色写错时，加载提示会列出可用名称。

装备与天赋使用同样的写法，脱下装备就失去该来源的效果。内功和外功在各自的 `affixes` 数组中用 `effect` 包一层。下面这条用于内功，练到 10 级且装备后才会出现三道青绿残影。外功去掉 `requiresEquippedInternalSkill`，达到等级后即生效。

```json
{
  "effect": {
    "type": "move_afterimage", "color": "青绿", "count": 3,
    "opacity": 0.5, "seconds": 0.33, "priority": 10
  },
  "minimumLevel": 10,
  "requiresEquippedInternalSkill": true
}
```

只复制移动中的人物画面。血条、名字、脚下阴影和点击区域始终只有一份。转向清掉上一路段的影子，最后半步淡出。撤销和瞬移不留影，移动路线、耗时、消耗和规则保持不变。可在试招场临时将主角的追加天赋改成 `["轻功大师", "神行百变"]` 验证高优先级的三道青绿，去掉追加天赋操作后重开新局验证普通移动。

## B05　通用人物特效

先在木人阵看小虾米。天赋「轻功大师」让衣服泛淡蓝光。选「打鸡血」点自己，获得「攻击强化」后，人物转成金橙色，出现气焰、脚底光环和名字旁的小图标。停在选招界面等 3 秒，看金色光圈再次升起。连续休息到「攻击强化」结束，光圈向下收起，其他强化效果消失，淡蓝光回来。关闭增强后仍能看到状态文字。完整的[预设表](examples/battle-presentation-style/data/battle-visual-effects.json)和[引用补丁](examples/battle-presentation-style/patches/visuals.patch.json)可以一起复制到自己的扩展中，按需保留操作。

### 写一次预设，多处引用

在 MOD 的 `data/battle-visual-effects.json` 中定义预设。文件可省略。每个 ID 在整套 MOD 中唯一，推荐带上作者或扩展名称。修改已有预设可用 `battleVisualEffect` 补丁目标，整体设置 `effects` 数组。

```json
[
  {
    "id": "山庄.烈阳",
    "effects": [
      {"type": "人物染色", "color": "橙色", "strength": 0.42},
      {"type": "呼吸发光", "color": "金", "strength": 0.46, "seconds": 1.6},
      {"type": "粒子", "preset": "气焰升腾", "color": "橙", "density": 22}
    ]
  },
  {
    "id": "山庄.幻身",
    "effects": [{"type": "透明", "opacity": 0.55}]
  }
]
```

每套预设至少选一种效果，同一类型只能写一次。以下 `color` 使用 B04 色表的 17 种具体颜色，带「色」与否均可。保留人物原色时省略染色层即可。

| 类型 | 写法和默认值 |
| --- | --- |
| 人物染色 | 必填 `color`。混色强度 `strength` 默认 0.25，大于 0 且不超过 1 |
| 透明 | 不透明度 `opacity` 默认 0.65，大于 0 且不超过 1。越小越透明，也会降低残影的不透明度 |
| 呼吸发光 | 必填 `color`。人物轮廓内的亮度增量 `strength` 默认 0.3，大于 0 且不超过 1。一次由暗到亮再变暗的 `seconds` 默认 2，范围 0.5～10 秒，跟随战斗加速 |
| 粒子 | 必填 `preset` 和 `color`。可选「光点上浮」「气焰升腾」「毒雾」，颜色由作者指定 |
| 脚底光环 | 必填 `color`。大小 `size` 默认 1，范围 0.5～1.1。不透明度 `opacity` 默认 0.8，大于 0 且不超过 1。旋转一圈的 `seconds` 默认 4，范围 1～30 秒 |
| 光盾 | 必填 `color`。大小 `size` 默认 1，范围 0.5～1.3。不透明度 `opacity` 默认 0.35，大于 0 且不超过 1。呼吸周期 `seconds` 默认 2，范围 0.5～10 秒。只显示外观，不提供额外减伤或吸收值 |
| 头顶标记 | 必填 `icon`，如 `icon/icon_teji_004`，按[普通图片引用](mod-data-patching.md)加载。小图标显示在名字左边 |
| 触发动画 | 必填 `color`。可分别控制出现、解除和定时播放，详见下文 |
| 自定义场景 | 必填 `scene`，如 `demo/lotus`。可选 `position` 为「脚底」（默认）、「身体」或「头顶」 |

粒子跟着人物移动，画在人物后面。无需提供图片，也不需要修改人物动画。只想加一点光，可以单独写一层 `{"type":"粒子","preset":"光点上浮","color":"青绿"}`。下列参数都可以省略。

| 参数 | 默认值 | 用途 |
| --- | --- | --- |
| `position` | 身体 | 「身体」从脚边升到肩头，「脚底」集中在脚边，「头顶」在头部附近短距离上浮 |
| `density` | 12 | 一组内的粒子数，整数 1～32 |
| `size` | 1 | 大小倍数，0.25～2 |
| `opacity` | 0.8 | 粒子自身的不透明度，大于 0 且不超过 1 |
| `speed` | 1 | 播放速度倍数，0.25～3。不会改变状态持续回合数 |

### 选择什么时候亮一下

只需要脚底一圈光时，用 `{"type":"脚底光环","color":"金"}` 即可。下面的例子额外启用一次性和周期动画。

```json
{
  "id": "山庄.护体",
  "effects": [
    {"type": "脚底光环", "color": "冰蓝", "opacity": 0.65},
    {"type": "触发动画", "color": "青", "enter": true, "exit": true, "interval": 3}
  ]
}
```

- `enter` 和 `exit` 默认都为 `true`。预设首次生效时光圈向上升，最后一个来源消失时光圈向下收。续期、同一预设增加来源和只改变优先级都不会重播。
- `seconds` 是单次动画时长，默认 0.6 秒，范围 0.15～2 秒。省略 `interval` 不会定时播放。填入 1～60 秒且大于 `seconds` 的间隔，就会定时再升起一次。只想定时播放时，把 `enter` 和 `exit` 都设为 `false`。
- 间隔跟随游戏时间和战斗加速，等待玩家选招时也会播放，与回合结算无关。每人同时最多一个触发动画。同一帧优先呈现新出现的效果，其次是解除。同类按优先级选一个。周期播放只取有间隔的最高优先级预设，已有动画播放时跳过本次。
- 败北、离场或关闭增强时清理表现，跳过解除动画。只有实际的状态、装备或功法变化才会改变战斗能力。

### 接入自己的 Godot 动画

1. 使用 `Node2D` 作为场景根，原点对准挂载位置。场景可用 `AnimationPlayer` 自动循环播放。避免放入会拦截输入的控件，也不要在场景中处理战斗逻辑。内置动画不要求提供这个文件。
2. 例如把[冰莲样例](examples/battle-effect-scene/lotus.tscn)放到 `res://assets/battle-effects/demo/lotus.tscn`，连同依赖导出 PCK，在扩展的 `mod.json` 用 `"packs": ["lotus.pck"]` 挂载。详见 [PCK 资源说明](mod-data-patching.md)。
3. 在预设的 `effects` 中添加 `{"type":"自定义场景","scene":"demo/lotus","position":"脚底"}`。`scene` 是上述目录下不带扩展名的相对路径，仅用文字、数字、短横线、下划线和目录分隔符。如需直接替换本页的烈阳示例，使用[冰莲补丁](examples/battle-effect-scene/lotus.patch.json)，扩展应依赖 `battle-presentation-style`。

自定义场景画在人物后面，跟随战棋单位，预设失效时由引擎释放。找不到文件或根节点类型不对时记录警告，其他效果仍然显示。换用身高差异大的角色时请复查挂载位置。

### 给状态、天赋或装备挂上预设

状态、天赋、装备都在 `affixes` 数组添加 `battle_visual`。比如下面的 `patches/appearance.patch.json` 让攻击强化和轻功大师共用烈阳，飘渺生效时再叠加半透明。已有数组用 `append` 保留原词缀，缺少数组的定义用 `merge` 新建。

```json
{
  "format": 2,
  "operations": [
    {
      "op": "append", "target": {"kind": "buff", "id": "攻击强化"},
      "path": ["affixes"], "values": [{"type": "battle_visual", "visualEffect": "山庄.烈阳", "priority": 10}]
    },
    {
      "op": "append", "target": {"kind": "talent", "id": "轻功大师"},
      "path": ["affixes"], "values": [{"type": "battle_visual", "visualEffect": "山庄.烈阳"}]
    },
    {
      "op": "append", "target": {"kind": "buff", "id": "飘渺"},
      "path": ["affixes"], "values": [{"type": "battle_visual", "visualEffect": "山庄.幻身"}]
    }
  ]
}
```

内外功沿用技能词缀的等级和装备条件。下面这条放在内功的 `affixes` 中，练到十级且装备才生效。外功去掉 `requiresEquippedInternalSkill`，达到等级后持续生效。

```json
{
  "effect": {"type": "battle_visual", "visualEffect": "山庄.烈阳", "priority": 5},
  "minimumLevel": 10,
  "requiresEquippedInternalSkill": true
}
```

### 多个来源同时生效

染色、透明度、呼吸发光、粒子、脚底光环、光盾、头顶标记和自定义场景各选一项。每一项都取最高 `priority`，默认为 0，同值按预设 ID 的序号顺序取最小者。需要指定先后时请用不同优先级。重复引用同一套效果只显示一份。示例中，同时有中毒（20）、恢复（15）和攻击强化（10）时，人物泛绿、脚底冒毒雾，同时保留金色呼吸光。解毒后，恢复的青绿光点接替毒雾。恢复也结束后，如果攻击强化仍在，就重新显示气焰。

状态持续时长由战斗规则决定。续期、抵抗、减弱和解除都按实际生效的状态更新。单独改变透明度或染色时，同周期呼吸光继续播放。血条、名字、脚底阴影和点击区域独立于人物材质。

## 开发与验收

按[战斗分层](battle-runtime-architecture.md)实施。Core 保存可选定义和出招时确定的表现，Content 校验数据，Presentation 计算落点和朝向，Godot 只处理画面和玩家开关。避免从技能中文名推断动作，禁止动画回调追加伤害或改变棋盘状态。

- 装配验证覆盖旧数据、全局配置、分招式覆盖、等级和奥义继承、无效数值。使用同一规则结果对照原版与增强落点。
- 画面对照覆盖横向与纵向、普通与暴击、连续受击、近远距离、自身、空格、群攻、镜像、加速、自动行动、死亡和退场。检查脚底复位、UI 稳定、操作恢复。

**护体演武**　在 Godot .NET 编辑器中打开 [battle_protection_test.tscn](../src/Game.Godot/Tests/battle_protection_test.tscn)，构建 C# 后按 F6。场景直接加载原版，使用工作区内的隔离目录。黄蓉发动武穆兵法后服用圣战之药，随后小虾米打木头人两次。测试控制行动顺序和随机输入，分别以 0.30 和 0.20 通过原有的 25% 概率判定流程。检查双色光盾、呼吸进度、金钟显示次数和回收。结束按 R 重播，Esc 退出。测试角色的技能和天赋仅在内存中添加。

在仓库根目录运行以下命令。后两步需已导入资源的 Godot .NET 版，`godot` 替换为本机可执行文件。

```sh
dotnet test tests/Game.Tests --filter "FullyQualifiedName~BattleVisualPlanTests|FullyQualifiedName~BattlePresentation_"
dotnet build src/Game.Godot/engine-free-rpg.csproj
godot --headless --path src/Game.Godot --fixed-fps 60 --script ../../tests/Godot/battle_motion.gd
godot --headless --path src/Game.Godot --fixed-fps 60 res://Tests/battle_protection_test.tscn
```

[场景测试](../tests/Godot/battle_motion.gd)检查动作峰值、移动打断、反向连续受击、残影朝向、转弯、五倍速、淡出和离场复位。还需要真人确认群攻遮挡、亮度、音画同步和长时间观看舒适度。动作特别明显时先降低幅度，再考虑增加时长。

## B05 光盾与 B10 触发动画

### 一种形状，多套配色

在 `battle-visual-effects.json` 中改 `color` 即可换色。`buffs.json` 的「防御强化」引用金色预设，优先级 10。「圣战」引用冰蓝预设，优先级 20。下面演示在自己的 MOD 中定义两种配色。

```json
[
  {
    "id": "山庄.金色护体",
    "effects": [{"type": "光盾", "color": "金", "size": 1, "opacity": 0.35, "seconds": 2}]
  },
  {
    "id": "山庄.冰蓝护体",
    "effects": [{"type": "光盾", "color": "冰蓝", "size": 1, "opacity": 0.35, "seconds": 2}]
  }
]
```

同一预设改色会影响全部引用者。只想改一种状态时，另建 ID，改该状态的 `battle_visual.visualEffect` 引用。给「防御强化」加词缀时保留原有防御加成。任何来源施加同一个 Buff 都会用同一外观。若只想表现某门武学的特性，应挂在它自己的词缀或发动事件上。

Godot 复用[脚底光环](../src/Game.Godot/scenes/ui/battle/battle_status_ring.tscn)的材质参数方式，为光盾单独画半透明球壳。中央清透、边沿明亮，亮暗随时间变化。每个单位独立设置颜色和动画进度。可叠加已有光环、粒子。同一人只显示一层持续光盾，沿用 B05 的优先级和同值排序，较高优先级消失后恢复下一层。

### 同一场战斗里的两种时机

以`internal-skills.json`为例。十级招式「乾卦九阳」带有「防御强化」，十级且装备该内功还会授予「金钟罩」。这两个效果的持续时间和触发条件不同。

| 玩家看到什么 | 如何决定显示时机 |
| --- | --- |
| 防御强化时身边有淡金光盾 | [BattleAppearance](../src/Game.Presentation/Battle/BattleAppearance.cs) 从生效的 Buff 取预设。续期不重播，失效后收起 |
| 挨打时金钟偶尔显形 | 金钟罩原有 25% 判定通过并执行防御修正时，B10 请求在天赋持有者身上播放一次。独立于台词概率，持有天赋本身不显示金钟 |
| 金钟散去后仍有淡金光盾 | 一次性演出结束只回收本次动画。持续层仍由当前生效的状态决定 |

### B10 在 Hook 条件通过后播放一次

在`talents.json`的 `hook` 内，`triggerAnimation` 与 `effects`、`speech` 同级。下面只展示新增字段，保留原条件、效果和台词。

```json
{
  "triggerAnimation": {"animation": "aoyi_jinzhong", "size": 0.54, "speed": 2}
}
```

`animation` 必填，使用技能动画目录下不含扩展名的 ID，可用文字、数字、短横线、下划线和目录分隔符 `/`。动画库需含不循环的 `default`。大小 `size` 默认 1，范围 0.1～2。速度倍数 `speed` 默认 1，范围 0.25～4。`res://assets/animation/skill/aoyi_jinzhong.tres`原长 1.25 秒，二倍速约 0.625 秒。设置仅作用于当前实例，不改变共用动画的「龙象般若功奥义.象跌势」和「少林.伏魔禅杖」。

Hook 条件通过且效果执行完毕后，在当前单位身上播放一次。单次 Hook 上下文内相同动画 ID 只取第一条，其他目标和独立命中各自处理。预览不发请求。技能演出对齐命中时点，无须等金钟播完再行动。与 B05 的「触发动画」不同，这里不跟踪预设进入、解除或定时播放。

条件通过只代表 Hook 发动。若自定义 Effect 在内部另做概率、资源或免死判定，`triggerAnimation` 无法分辨内部失败。要表现这类成功事件，需从成功分支发出请求，见[战斗 Hook 设计](battle-effect-phase-hook-design.md)。
