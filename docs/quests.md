# 江湖簿与任务编写

从地图的日志按钮打开江湖簿。左侧按状态展开条目，右侧查看当前目标、线索、约期和已经发生的经过。点「追踪任务」后，地图右上角会出现可收起的追踪栏。点其中一条可回到对应页。「江湖手记」每页显示最近的 20 条公开记事，可向前翻阅。人物面板的「列传」先显示小传，再按发生顺序显示与此人有关的往事。

**先写事实，再让任务读事实。** 剧情负责选择、战斗、交付和改变世界。任务只读这些结果。任务推进时，经过、手记和列传共用同一条记录，无需再调用 `journal()`。

主 MOD 与 addon 都可在 `data/quests/` 及其子目录放置 JSON 对象或数组。已有 MOD 可以完全省略这个目录。定义全局使用唯一的 `id`，建议加 MOD 前缀。修改其他包已有任务，按[补丁规则](mod-data-patching.md)使用 `{"kind":"quest","id":"目标ID"}`。

## 第一次写任务，先让它显示出来

在自己的 MOD 里创建 `data/quests/寻找师父.json`，复制下面的内容。重新启动游戏，启用这个 MOD，进入地图后打开「江湖簿 → 支线 → 进行中」，就能看到「寻找失踪的师父」。

```json
{
  "id": "my_mod.find_master",
  "title": "寻找失踪的师父",
  "category": "side",
  "description": "师父离开山门已有半个月，至今音讯全无。",
  "stages": [
    {
      "id": "团聚", "when": "has_flag('my_mod_found_master')",
      "status": "completed",
      "text": "终于找到师父了，回去给师妹报个平安。"
    },
    {
      "id": "打听",
      "when": "true",
      "text": "去长安酒楼打听师父的下落。",
      "clue": "临走前，师父提过酒楼里有位旧友。"
    }
  ]
}
```

这里的 `"when": "true"` 让「打听」默认出现。注意 `"true"` 要带引号。确认显示正常后，可以改成由剧情控制。

1. 把「打听」的条件改成 `"when": "has_flag('my_mod_promised')"`。保留「团聚」在前，优先判断结局。
2. 在已有 `.story` 里，玩家答应师妹的选项下写 `set_flag('my_mod_promised')`。拒绝时不写。
3. 在真正找到师父的分支里写 `set_flag('my_mod_found_master')`。任务移入「已完成」。若先找到了师父，也不会虚构答应师妹的经过。

已有段落完成、物品或变量能说明结果时直接复用。标题和提示可以随时改。酒楼、人物和对话入口仍由地图与剧情定义。

## 给已有故事增加指引

已经有明确剧情事实时，只需增加定义。下面的传闻在角色听到消息后才出现，确认消息后以同一 ID 转入奇遇。条件按数组从上到下检查，首个成立的阶段生效，未命中则隐藏。应把更晚、更具体的阶段放在前面。

```json
{
  "id": "ferry.letter",
  "title": "渡口传闻",
  "category": "encounter",
  "stages": [
    {
      "id": "met", "when": "has_flag('ferry_met')",
      "title": "送信人",
      "status": "completed", "text": "渡口那个等船的人，原来是替我送信的故人。"
    },
    {
      "id": "heard", "status": "rumor", "when": "has_flag('ferry_heard')",
      "text": "茶客说，有人在渡口等了三日。",
      "clue": "那人总向北岸张望。"
    }
  ]
}
```

在茶客透露消息的分支写 `set_flag('ferry_heard')`，在真正见到送信人后写 `set_flag('ferry_met')`。有现成的标记就直接复用。只有在该段的所有出口都意味着同一件事时才用 `story_completed()` 判断结果。玩家回绝了请求，交谈本身也可能正常结束。

## 手动接取、限时、失约与结算

当作者需要明确选择某个阶段，可在剧情中使用 `quest_set`。此时会一直采用该阶段，直到再次指定，或用 `quest_clear` 恢复自动判断。省略 `when` 的阶段只供手动指定。示例文件 `data/quests/boat.json` 与 `data/stories/boat.story` 可以配套使用，地图入口调用 `story('ferry_问船')`。

```json
{
  "id": "ferry.boat", "title": "渡资", "description": "老船家愿意等我两天。",
  "stages": [
    {
      "id": "waiting", "text": "带十两银子回去找老船家。", "timeKey": "ferry_due",
      "objectives": [{"text": "备足银两", "count": "silver", "target": 10}]
    },
    {"id": "paid", "status": "completed", "text": "银钱付清，老船家已解开缆绳。"},
    {"id": "late", "status": "missed", "text": "约好的时辰已经过去。"}
  ]
}
```

```text
# ferry_问船
if quest_is('ferry.boat', 'paid') or quest_is('ferry.boat', 'late')
  return
if quest_is('ferry.boat', 'waiting')
  if silver >= 10
    change_silver(-10)
    clear_time_key('ferry_due')
    quest_set('ferry.boat', 'paid')
  else
    老船家：还差些银子，莫急。
  return
老船家：我再等你两天，如何？
- 劳烦了。
  set_time_key('ferry_due', 2, 'ferry_误船')
  quest_set('ferry.boat', 'waiting')
- 不必等我。
  return

# ferry_误船
if quest_is('ferry.boat', 'waiting')
  quest_set('ferry.boat', 'late')
```

`timeKey` 只引用已有约定。剧情设置时钟和到期结果，江湖簿显示绝对日期。距约定一天以内会提示，严格超过约定时辰后由现有的到期剧情机制处理。主动办妥或退出时应清除对应计时。目标达标只改变展示，是否交付、扣除物品、发奖或开启后续由剧情决定。

## 字段与规则

| 字段 | 作用 |
| --- | --- |
| 任务 `id`、`title`、`stages` | 必填。阶段至少一个，阶段 ID 在任务内唯一 |
| `category` | `main` 主线、`side` 支线（默认）、`sect` 门派、`encounter` 奇遇。旧定义用 `category` 写的 `rumor` 仍按传闻展示 |
| 阶段 `id`、`text` | 必填。进行中写下一步，结局写已知结果 |
| 阶段 `title`、`category`、`description` | 覆盖任务标题、分类及背景。隐藏结局应放在各自阶段内 |
| 阶段 `status` | `rumor` 传闻、`available` 可接取、`active` 进行中（默认）、`completed` 已完成、`missed` 已错过、`failed` 未达成、`declined` 已谢绝 |
| 阶段 `clue`、`timeKey` | 线索文字和剧情计时标识，均可省略 |
| 阶段或目标 `mapId`、`locationId` | 指定地图及可选地点。仅指定地图时指向入口。目标未设去处时继承阶段去处。解谜时均可不填 |
| 阶段或目标 `storyId` | 指向地图上直接调用该段的 `story('段名')` 事件，可用地图和地点限制范围。同一地点选中了其他事件时不亮标 |
| 阶段 `hints` | 数组，每项包含 `text` 和可选布尔表达式 `when`。只提示已经有依据的条件 |
| 任务和阶段 `characterIds` | 人物 ID 数组，取并集，主角自动计入。任务层仅写真正贯穿任务的人物，其余写在相应阶段 |
| 阶段 `journalText`、`inJournal` | 记事默认复用 `text`，可另写回顾。设 `inJournal` 为 false 时只记入经过和关联列传 |
| 阶段 `inBook` | 默认 true。仅 `available` 可设为 false，作为纯地图发现提示，不列入江湖簿、不可追踪，也不发更新通知或生成记事 |
| 目标 `id`、`journalText` | 同时提供稳定 ID 与回顾文字，达成时记一次。避免把每次计数变化都写成往事 |
| 阶段 `objectives` | 每项目标写 `text`，可附 `doneText`。二选一使用布尔表达式 `done` 或数字表达式 `count`。计数上限 `target` 默认为 1。多项目标的列表进度按达成项数统计 |

条件沿用[剧情表达式](game-dsl-v3.md)。任务内禁用 `chance()` 和 `quest_is()`，以免刷新时改变结果或造成循环。随机奇遇应先在地图或剧情中决定，再用已知事实显示。动态变量先用 `has_var()` 保护，查询非主角等级时先用 `in_team()` 判断。需要永久保留的结果应记录在剧情状态中，避免交出物品后退回旧阶段。

### 地图与人物

每处由 `MapMarkerResolver` 选出一个提示，按下列顺序优先显示。传闻、隐藏、已达成目标和结局不标。

1. 追踪中显示金色 ◆ 和金色地名，沿全局最短路径引导，可经大地图前往其他区域。
2. 可接取在右上角显示跳动的红色感叹号，地名不加前缀。沿同一区域的最短路径逐层提示。例如目标在三清殿，大地图上的武当派、派内的三清殿入口、殿内的目标点都能亮标。提示到大地图为止，长安城和客栈通往大地图的出口不会因此亮标。
3. 未追踪的进行中任务显示浅色 ◇，只提示本地目标和大地图入口。

入口按静态跳转计算，不能保证后续关卡都开放。指定 `storyId` 时，目标点必须实际选中该剧情。提示不重新掷骰。`repeatMode` 只决定能否重复触发。

若奇遇要在碰面后才揭晓，可在接取前的阶段写 `"status": "available", "inBook": false, "text": "殿中似乎有人。"`，并指定去处。此时悬停提示的任务部分只显示该阶段的 `text`。推进到默认可见的阶段后，任务进入江湖簿并从该阶段开始记事。`inJournal` 单独控制记事是否出现在江湖手记时间线。

人物定义填写 `"biography": "初见时能知道的来历与性情。"`。旧包可按定义 ID 读取 `人物.<ID>`。同行和分别自动记录，换队形或从跟随转成正式队员不会重记。独立见闻可以写 `journal('无量山洞中，段誉与陈家洛研习《庄子》。', ['段誉', '陈家洛'])`。第二个参数使用稳定人物实例 ID，省略时仅关联主角。

### 存档与提交

只存手动阶段、追踪 ID 和本局已写下的记事快照。旧档恢复原日志，依现有事实计算当前任务，不补写未知分支与日期。缺失的手动阶段回退到条件判断。未装配或求值失败的任务保留追踪。成功提交时隐藏、完成或错过会停止追踪。修改标题不影响进度，改任务、阶段或目标 ID 会影响历史关联。剧情中查询立即生效，界面在最外层流程提交后更新。取消或读档会丢弃未提交记事。
