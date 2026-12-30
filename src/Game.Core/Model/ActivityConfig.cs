namespace Game.Core.Model;

public sealed record SpecialBattleConfig
{
    public string TrialBattleId { get; init; } = "试炼之地_战斗";
    public string TrialLoseStoryId { get; init; } = "original_试炼之地.失败";
    public string TrialWinFallbackStoryId { get; init; } = "霹雳堂_胜利";
    public string HuashanTowerId { get; init; } = "华山论剑";
    public string HuashanWinStoryId { get; init; } = "original_华山论剑分枝判断";
    public string ZhenlongqijuBattleId { get; init; } = "珍珑棋局_战斗";
    public string ZhenlongqijuWinStoryId { get; init; } = "珍珑棋局_胜利";
    public string ZhenlongqijuLoseStoryId { get; init; } = "珍珑棋局_失败";
    public string DefaultTowerRewardId { get; init; } = "黑玉断续膏";
    public string TrialWinStoryPrefix { get; init; } = "霹雳堂_";
    public string ArenaPrefix { get; init; } = "arena_";
}

public sealed record TrainingStage(string StoryId, int LevelLimit);

public sealed record TrainingConfig
{
    public int InitialLevelLimit { get; init; } = 12;
    public IReadOnlyList<TrainingStage> Stages { get; init; } =
    [
        new("mainStory_黑暗的阴影1", 18),
        new("mainStory_神秘剑客1", 22),
        new("mainStory_紧急1", 25)
    ];
    public IReadOnlyList<string> UniqueRewardIds { get; init; } =
    [
        "金丝道袍", "阔剑", "精钢拳套", "金刚杵", "柳叶刀", "罗汉拳谱", "天山掌法谱", "松风剑法秘籍",
        "华山剑法秘籍", "三分剑术", "雷震剑法秘籍", "南山刀法谱", "袖箭秘诀", "拂尘秘诀", "蛇鹤八打",
        "君子剑", "淑女剑", "黄金项链", "乌蚕衣", "凌波微步图谱", "天下轻功总诀"
    ];
}

public sealed record RandomEnemyConfig
{
    public string InternalSkillId { get; init; } = "基本内功";
    public IReadOnlyList<string> TemplateIds { get; init; } =
    [
        "小混混", "小混混2", "小混混3", "小混混4", "无量剑弟子", "全真派入门弟子", "童姥使者",
        "明教徒", "峨眉弟子", "青城弟子", "全真派弟子", "天龙门弟子", "丐帮弟子", "五毒教弟子"
    ];
    public IReadOnlyList<string> FemaleOnlyTalentIds { get; init; } = ["大小姐"];
    public IReadOnlyList<string> ExcludedFemaleTalentIds { get; init; } = ["好色"];
}
