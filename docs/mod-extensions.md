# MOD 自定义玩法与历练界面

用 JSON 定义数据、规则、动作和界面，用 `.story` 编写剧情。引擎负责校验、存读档和刷新。从下方的行医示例开始，替换为你的主 MOD ID 即可。

## 只想加一个自定义属性

例如新建 `mods/clinic/`，先写三个文件。已在开发自己的 MOD 时，沿用原清单，把下文的 `clinic.` 换成自己的清单 ID 加英文句点。

**第一步**　在 `mod.json` 声明依赖。

```json
{
  "id": "clinic", "name": "行医记", "version": "1.0.0",
  "type": "addon", "dependencies": ["jyxr-base"], "saveImpact": "gameplay"
}
```

**第二步**　在 `data/fields/practice.json` 定义数值。

```json
{
  "id": "clinic.practice", "target": "run", "type": "number",
  "default": 0, "min": 0, "max": 100, "overflow": "clamp"
}
```

**第三步**　在 `data/views/practice.json` 声明展示。

```json
{
  "id": "clinic.summary", "slot": "hero.adventure", "title": "行医记",
  "columns": [
    { "label": "医术", "value": "field_number('clinic.practice', 'run')" },
    { "label": "评价", "value": "field_number('clinic.practice', 'run') >= 30 ? '小有心得' : '初学'" }
  ]
}
```

重新加载并启用后，在自己的剧情治疗成功分支里写下第一行即可增加医术。也可在启用控制台的测试环境执行第一行。下面的条件与对白只写在剧情里。

```text
field_add('clinic.practice', 'run', 5)
if field_number('clinic.practice', 'run') >= 30
  老郎中：这回你来开方，我来抓药。
```

## 目录和接口速查

所有目录均为可选目录，可分子目录。每个 JSON 文件可写一个对象或对象数组。每类定义的 ID 都要唯一。新增用完整定义，修改已有定义用[结构化补丁](mod-data-patching.md)。

| 相对 MOD 的目录 | 补丁 kind | 用途 | 用途示例 |
| --- | --- | --- | --- |
| `data/fields/` | `field` | 声明类型、合法值、目标和默认值 | 人物与门派 |
| `data/collections/` | `collection` | 自建商号、地区、帮会等对象集合 | 见下文「自建对象」 |
| `data/rules/` | `rule` | 带参数的只读计算 | 交情和报价 |
| `data/actions/` | `modAction` | 复用一组有条件的操作 | 研读医书 |
| `data/subscriptions/` | `subscription` | 监听引擎事件或其他包的信号 | 入队、战斗和物品 |
| `data/views/` | `view` | 单值、列表、排名和操作按钮 | 三个历练分组 |

## 从旧剧情迁移，哪些地方值得改

| 过去的写法 | 什么时候继续用 | 什么时候改用扩展 |
| --- | --- | --- |
| 剧情变量、`set_flag` | 某一段剧情只记一次选择 | 多个人物或势力都要有同一种属性，或者需要范围检查和列表展示 |
| `story_completed` | 判断有没有经历过这一段 | 同一段能答应也能拒绝，后续需要知道结果时，写一个限定取值的文本字段 |
| `favorability`、道德、银两 | 游戏已经提供的数值直接查询 | 想独立表达信任、知情、承诺或欠款时，另建字段。避免复制原有数值 |
| 地图和世界触发 | 判断当前条件是否满足，例如医术达到 30 后出现名医 | 每次取得某物或胜利都要记一笔时，用事件订阅 |
| 江湖簿和日志 | 告诉玩家下一步去哪、曾经做过什么 | 要展示当前数值、比较排名或让玩家点击操作时，用历练视图 |

## 进阶练习，做一个能点的行医系统

沿用上面的 `clinic` 示例。完成下面四步后，不开控制台也能测试。每次点击「研读」增加 5 点医术。第六次达到 30 后按钮变灰。胜利还可以增加 1 点，最高 100。

**第一步**　将下列规则保存为 `data/rules/study.json`。参数 `threshold` 由调用方提供，同一条规则可用于多处剧情。

```json
{
  "id": "clinic.ready", "type": "bool",
  "parameters": [{ "name": "threshold", "type": "number" }],
  "value": "field_number('clinic.practice', 'run') >= threshold"
}
```

**第二步**　把动作保存为 `data/actions/study.json`。动作本身也检查条件，防止有人绕过按钮，从剧情反复调用以超过研读上限。

```json
{
  "id": "clinic.study", "when": "not rule_bool('clinic.ready', 30)",
  "steps": [
    { "call": "field_add('clinic.practice', 'run', 5)" },
    { "when": "field_number('clinic.practice', 'run') > 30", "call": "field_set('clinic.practice', 'run', 30)" }
  ]
}
```

**第三步**　将原来 `data/views/practice.json` 的内容替换为下列定义。不要再新增一个同 ID 的文件。

```json
{
  "id": "clinic.summary", "slot": "hero.adventure", "title": "行医记",
  "columns": [
    { "label": "医术", "value": "field_number('clinic.practice', 'run')" },
    { "label": "评价", "value": "rule_bool('clinic.ready', 30) ? '小有心得' : '初学'" }
  ],
  "button": {
    "label": "研读", "enabledWhen": "not rule_bool('clinic.ready', 30)",
    "call": "run_action('clinic.study')"
  }
}
```

**第四步**　保存 `data/subscriptions/battle.json`，每次胜利都增加一点。该订阅不经过研读动作，所以 30 点后仍可通过实战提升。

```json
{
  "id": "clinic.after_battle", "event": "battle_ended",
  "handler": {
    "when": "event_result == 'win'",
    "call": "field_add('clinic.practice', 'run', 1)"
  }
}
```

**验证方法**　从 0 开始，连续研读两次得到 10。存档后再研读一次得到 15，读回刚才的进度应恢复到 10。接着研读到 30，再用一次胜利确认数值变成 31。此时执行 `run_action('clinic.study')` 应保持 31，执行 `mod_history('clinic.practice')` 能查到胜利订阅的记录。

想让另一个扩展按医术开放新剧情，在它的清单中声明对 `clinic` 的依赖，然后在选项旁写 `if rule_bool('clinic.ready', 30)`。这样对方只需要知道是否达标，具体经验字段可以保持私有。

## 接口细节

### 字段和存读档

代码插件通过 `IModFieldReader` 查询字段。角色字段以角色定义 ID 为目标，规则上下文中可取 `Source?.DefinitionId`。在 `OnSessionCreated` 的回调中使用 `Extensions.Set/Add/ResetField/Run`，多项同步写入使用 `Extensions.Apply`，任一目标或值非法时整个批次取消。字段变更事件在提交后发布。复杂数据可独立注册带版本的 JSON 状态，迁移流程见 [API 3 开发指南](mod-runtime-plugins.md)。

| 字段定义 | 用法 |
| --- | --- |
| `target` | `run` 使用固定目标 `'run'`。其余可用 `sect`、`character` 或自建集合 ID，查询和写入时传对应成员 ID。人物按角色定义 ID 共享数据 |
| `type`、`default` | `number`、`bool`、`text` 分别对应 JSON 数值、布尔值、字符串，默认值必须同类型 |
| `min`、`max`、`overflow` | 数值可单独设上下限，默认 `reject` 拒绝越界，`clamp` 将结果限制到边界 |
| `choices` | 文本字段可限定互斥结果，例如 未寄、待领、已领 |
| `access` | 默认 `private`。设置 `publicRead` 后，显式依赖本包的其他包可读，写入仍由拥有者负责 |

| 查询或命令 | 说明 |
| --- | --- |
| `field_number(id, target)`、`field_bool(id, target)`、`field_text(id, target)` | 分别返回数值、布尔和文本。读取未写入的合法目标得到默认值，不会创建记录 |
| `field_set(id, target, value)` | 写入显式值。即使等于默认值也会保留覆盖 |
| `field_add(id, target, delta)` | 增减数值，负数表示减少 |
| `field_reset(id, target)` | 删除覆盖，恢复跟随定义的默认值 |

字段、规则、动作、信号 ID 在内容中都用字符串字面量。目标可以取变量，例如 `row_id`。同一段剧情的下一行立即读到新值。外层流程成功提交后，界面收到每个字段的最终变化。取消或异常时随检查点恢复。字段随进度保存，新周目重置，不写入跨档生涯记录。

旧档缺少字段时读默认值。关闭可选包后，如果游戏能继续读取该档，未启用字段的记录会随再次保存保留。重装同版本可恢复。修改字段类型、目标类型或将合法范围收窄到旧值之外会阻止不兼容记录载入。需要更换含义时请给新字段独立 ID，保留旧定义供剧情迁移。补丁不能直接改字段类型、目标、访问级别或整条替换字段。

### 自建对象

例如在 `data/collections/shops.json` 写入以下内容。

```json
{
  "id": "clinic.shops",
  "entries": [{ "id": "north", "name": "北市药铺" }, { "id": "south", "name": "南市药铺" }]
}
```

给 `clinic.credit` 字段设 `"target": "clinic.shops"`，给列表设 `"source": "clinic.shops"`，即可逐家读写，例如 `field_add('clinic.credit', 'north', 3)`。集合只提供身份与显示名，实际商店交易由游戏的商店服务处理。

### 规则、动作和跨包使用

规则声明 `id`、返回值 `type` 和表达式 `value`。动作声明 `id`、可选条件 `when` 和非空 `steps`。两者都能用 `parameters` 按位置声明参数，如 `[{"name":"school","type":"text"}]`。参数只在当前调用内使用。调用其他动作时显式传值。

```text
rule_bool('clinic.ready', 30)
run_action('clinic.study')
```

第一行是可用于条件、目标、赋值或展示的表达式。第二行是剧情命令。数值和文本规则可用 `rule_number` 和 `rule_text` 查询。

动作的每一步与订阅的 `handler` 都是 `{"when":"可选条件","call":"一次调用"}`。只允许 `field_set`、`field_add`、`field_reset`、`run_action` 和 `emit_signal`。每步可以看到前面步骤的结果。动作失败时整组字段写入撤销。需要对白、战斗、加入队伍或发物品时，在剧情中根据结果分支处理。

跨包合作先在 `dependencies` 写明直接依赖。依赖包可调用公开规则和动作，不能直接写拥有者的字段。动作自己检查条件，避免把防止重复领取的逻辑只放在按钮上。示例中 `clinic.study` 会复查医术等级。ID 与来源的检查用于数据协作，调试控制台允许直接查改测试数据。

### 订阅事件

| `event` | `event_id` | `event_value` | `event_result` |
| --- | --- | --- | --- |
| `item_acquired` | 物品 ID | 获得数量 | 空串 |
| `party_joined` | 正式入队角色的定义 ID | 1 | 本次角色实例 ID |
| `battle_ended` | 战斗 ID | 胜利 1，其他 0 | `win`、`lose` 或剧情返回的 `timeout` |
| 自定义信号 | 作者传入的文本 | 作者传入的数值 | 空串 |

例如在研读动作里调用 `emit_signal('clinic.studied', 'run', 5)`，其他包用同名 `event` 接收。自定义信号须有对应的发出调用。正式队员离队后重新加入会再次触发，已经在队时重复调用不会触发。初始队伍和读档重建不补发事件。

订阅按 `order` 从小到大执行，同值保持装配顺序。订阅同步运行，内嵌信号与发起它的动作一起提交。内置事件的一组订阅失败时，撤销该组字段更改，保留已经发生的游戏行为并记录警告。没有后台队列或重放。禁止循环调用，运行期还限制调用深度和操作数。

### 历练页

当前扩展位置为 `hero.adventure`，位于人物好感下方、生涯统计上方。每组必填 `id`、`slot`、`title`、非空 `columns`，每列填写 `label` 和表达式 `value`。普通文字用表达式字符串字面量，例如 `"value": "'武当派'"`。显示值按普通文本绘制。

- `template` 默认为 `single`，一行展示本轮数据。设置 `list` 后可用 `source` 逐行列出门派、角色或自建集合。
- `row_id`、`row_name` 是当前行的 ID 和显示名。用 `visibleWhen` 过滤行。空组默认隐藏，设 `hideWhenEmpty: false` 可显示「暂无」。
- `order` 控制组顺序。`sortBy` 是数值表达式，默认降序，`descending: false` 改为升序。同分按稳定 ID 排序。`limit` 取前几名。每页显示 8 行。
- 每行可声明一个 `button`，填写 `label`、可选 `enabledWhen`、`call`。只允许 `run_action(...)`。点击时重新检查当前存档、可见行和条件。
- 规则、动作、视图、订阅中禁用 `chance()`，规则中还禁用 `quest_is()`。随机结果请在原剧情选定并记入状态。包含随机条件的地点保留本次抽取，等正常地图刷新再判断。确定性地点可以随字段提交即时更新。

### 调试

在已开启的游戏控制台输入下列指令。第一行解释当前条件，第二行显示该字段最近的提交，第三行模拟医术变化。

```text
mod_explain("rule_bool('clinic.ready', 30)")
mod_history('clinic.practice')
field_add('clinic.practice', 'run', -5)
```

解释只计算本次访问到的表达式，短路跳过的部分不会执行，也不会重新抽取随机数。`mod_history()` 可省略筛选，内存保留最近 100 条变化，控制台每次显示最多 10 条。读档会清空追踪。数值直接写入时显示命令，动作或订阅写入时显示对应 ID。

| 现象 | 检查方法 |
| --- | --- |
| 加载报告重复定义 | 查看报错中的两个路径。改已有对象应使用补丁，新增对象请换 ID |
| 其他包不能读取 | 检查字段的 `publicRead`、调用包的直接依赖和加载顺序 |
| 读到默认值却看不见人物 | 检查列表的 `visibleWhen` 与角色定义 ID。相识应单独登记，不靠好感是否为零判断 |
| 任务没有出现 | 用 `mod_explain` 检查任务和地图条件，并确认订阅包在事件发生前已启用 |
| 条件正确但事件没有执行 | 检查事件发生时间、订阅日志和载荷类型。条件成立描述当前状态，订阅响应新发生的事件 |

更多入口见[剧情命令与表达式](game-dsl-v3.md)、[江湖簿](quests.md)、[运行时代码插件接口](mod-runtime-plugins.md)和[自动化示例](../tests/Game.Tests/ModExtensionTests.cs)。
