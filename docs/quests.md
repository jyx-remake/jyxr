# 江湖簿与任务编写

从地图的日志按钮打开江湖簿。左侧按状态展开条目，右侧查看经过、目标、线索和约期。点「追踪任务」后，地图右上角会出现可收起的追踪栏。点其中一条可回到对应页。「江湖日志」按时间倒序保留 `journal()` 的文字。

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
      "id": "打听",
      "when": "true",
      "text": "去长安酒楼打听师父的下落。",
      "clue": "临走前，师父提过酒楼里有位旧友。"
    },
    {
      "id": "团聚",
      "status": "completed",
      "text": "终于找到师父了，回去给师妹报个平安。"
    }
  ]
}
```

这里的 `"when": "true"` 让第一阶段默认出现。注意 `"true"` 要带引号。确认显示正常后，可以改成由剧情控制。

1. 删掉整行 `"when": "true",`。两个阶段都没有条件，任务起初就会隐藏。
2. 在已有 `.story` 里，玩家答应师妹的选项下写 `quest_set('my_mod.find_master', '打听')`。拒绝分支不用写这句。
3. 在真正找到师父的分支里写 `quest_set('my_mod.find_master', '团聚')`。任务移入「已完成」。

第一对引号里填任务的 `id`，第二对填阶段的 `id`。标题和提示可以随时改。JSON 只提供指引，酒楼、人物和对话入口仍由地图与剧情定义。

## 给已有故事增加指引

已经有明确剧情事实时，只需增加定义。下面的传闻在角色听到消息后才出现，确认消息后以同一 ID 转入奇遇。条件按数组从上到下检查，首个成立的阶段生效，未命中则隐藏。应把更晚、更具体的阶段放在前面。

```json
{
  "id": "ferry.letter",
  "title": "渡口传闻",
  "category": "rumor",
  "stages": [
    {
      "id": "met", "when": "has_flag('ferry_met')",
      "category": "encounter", "title": "送信人",
      "status": "completed", "text": "渡口那个等船的人，原来是替我送信的故人。"
    },
    {
      "id": "heard", "when": "has_flag('ferry_heard')",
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
| `category` | `main` 主线、`side` 支线（默认）、`sect` 门派、`encounter` 奇遇、`rumor` 传闻 |
| 阶段 `id`、`text` | 必填。进行中写下一步，结局写已知结果 |
| 阶段 `title`、`category`、`description` | 覆盖任务标题、分类及背景。隐藏结局应放在各自阶段内 |
| 阶段 `status` | `active` 进行中（默认）、`completed` 已完成、`missed` 已错过、`failed` 未达成、`declined` 已谢绝 |
| 阶段 `clue`、`timeKey` | 线索文字和剧情计时标识，均可省略 |
| 阶段 `mapId`、`locationId` | 指定已知地图及可选地点。追踪时标记当前可见的地点与直接通往目标地图的静态地图入口。不会自动寻路或重新抽取事件 |
| 阶段 `objectives` | 每项目标写 `text`，可附 `doneText`。二选一使用布尔表达式 `done` 或数字表达式 `count`。计数上限 `target` 默认为 1。多项目标的列表进度按达成项数统计 |

条件沿用[剧情表达式](game-dsl-v3.md)。任务内禁用 `chance()` 和 `quest_is()`，以免刷新时改变结果或造成循环。随机奇遇应先在地图或剧情中决定，再用已知事实显示。动态变量先用 `has_var()` 保护，查询非主角等级时先用 `in_team()` 判断。需要永久保留的结果应记录在剧情状态中，避免交出物品后退回旧阶段。

存档只新增手动阶段 ID 和追踪 ID。旧档由现有剧情事实推导能确定的进度。未装配的任务不会出现在列表中。修改文本可以保留进度，改任务或阶段 ID 会影响既有存档。剧情执行期间查询立即生效，界面在整段流程提交后更新，取消或读档恢复对应状态。

本仓库提供任务系统和上面的独立示例。实际任务由启用的 MOD 提供。没有任务定义时仍可翻阅江湖日志。
