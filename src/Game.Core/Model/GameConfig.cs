namespace Game.Core.Model;

public sealed class GameConfig
{
	[System.Text.Json.Serialization.JsonIgnore]
	public VoiceCatalog Voices { get; } = new();
	public BattleVoiceSettings BattleVoice { get; init; } = new();
	public string MainMenuMusic { get; init; } = "音乐.武侠回忆";
	public string MainMenuBackground { get; init; } = "地图.桃花岛";
	public double RoundEnemyAttackAddRatio { get; init; } = 0.1d;
	public double RoundEnemyDefenceAddRatio { get; init; } = 0.08d;
	public double RoundEnemyHpAddRatio { get; init; } = 0.15d;
	public double RoundEnemyMpAddRatio { get; init; } = 0.15d;
	public int RoundsPerMaxSkillLevelIncrease { get; init; } = 2;
	public int RoundsPerNpcSkillLevelIncrease { get; init; } = 2;
	public int DefaultMaxBattleSpTime { get; init; } = 3000;
	public bool ConsoleEnabled { get; init; } = true;
	public int ChestBaseCapacity { get; init; } = 16;
	public int ChestPerRoundCapacity { get; init; } = 6;
	public int MaxExternalSkillCount { get; init; } = 12;
	public int MaxInternalSkillCount { get; init; } = 8;
	public int MaxAttribute { get; init; } = 300;
	public int MiniGameMaxAttribute { get; init; } = 70;
	public ItemRequirementStatSource ItemRequirementStatSource { get; init; } = ItemRequirementStatSource.Final;
	public bool MaximizeNewPartyCharacterSkills { get; init; } = true;
	public bool IgnoreSkillBookLevelLimit { get; init; }
	public int BaseExternalSkillMaxLevel { get; init; } = 10;
	public int BaseInternalSkillMaxLevel { get; init; } = 10;
	public int AbsoluteSkillMaxLevel { get; init; } = 20;
	public int MaxHpMp { get; init; } = 10000;
	public int MaxHpMpPerRound { get; init; } = 1000;
	public int MaxLevel { get; init; } = 30;
	public int BattlePlayerTeam { get; init; } = 1;
	public double BattleGoldDropChance { get; init; } = 0.005d;
	public double OrdinaryBattleDropChance { get; init; } = 0.1d;
	public double HardModeCanzhangDropRate { get; init; } = 0.015d;
	public double CrazyModeCanzhangDropRate { get; init; } = 0.03d;
	public double CrazyModeCanzhangDropRatePerRound { get; init; } = 0.005d;
	public double CanzhangMaxHardSkill { get; init; } = 8d;
	public double CanzhangMaxHardInternalSkill { get; init; } = 8d;
	public double CanzhangDropRateInternalRate { get; init; } = 2d;
	public List<EquipmentRandomAffixCountWeight> EquipmentRandomAffixCountWeights { get; init; } = [];
	public string InitialStorySegmentId { get; init; } = "开局答题";
	public List<string> SelectablePortraitIds { get; init; } = [
		"头像.主角", "头像.主角3", "头像.主角4", "头像.魔君", "头像.全冠清",
		"头像.李白", "头像.林平之瞎", "头像.侠客2",
		"头像.归辛树", "头像.狄云", "头像.独孤求败", "头像.陈近南", "头像.石中玉",
		"头像.商宝震", "头像.尹志平", "头像.流浪汉", "头像.梁发", "头像.卓一航", "头像.烟霞神龙",
		"头像.双手开碑", "头像.流星赶月", "头像.盖七省", "头像.公子1", "头像.主角2",
	];

	public List<string> RandomBattleMusics { get; init; } = [
		"战斗音乐.云狐之战", "战斗音乐.暮云出击", "战斗音乐.山谷行进", "战斗音乐.山谷行进2",
		"战斗音乐.2", "战斗音乐.3", "战斗音乐.4", "战斗音乐.5",
		"音乐.天龙八部.紧张感3", "音乐.天龙八部.紧张感4",
	];
	public List<string> EnemyRandomTalentIds { get; init; } = [
		"飘然", "斗魂", "哀歌", "奋战", "百足之虫", "真气护体", "暴躁", "金钟罩",
		"诸般封印", "刀封印", "剑封印", "奇门封印", "拳掌封印", "自我主义", "大小姐",
		"破甲", "好色", "瘸子", "白内障", "左手剑", "右臂有伤", "拳掌增益", "剑法增益",
		"刀法增益", "奇门增益", "锐眼",
	];
	public List<string> EnemyRandomTalentCrazy1Ids { get; init; } = [
		"百足之虫", "真气护体", "金钟罩", "苦命儿", "老江湖", "暴躁", "灵心慧质",
		"精打细算", "白内障", "右臂有伤", "神经病", "鲁莽",
	];
	public List<string> EnemyRandomTalentCrazy2Ids { get; init; } = [
		"斗魂", "奋战", "暴躁", "自我主义", "破甲", "铁拳无双", "素心神剑", "左右互搏",
		"博览群书", "阴谋家", "琴胆剑心", "追魂", "铁口直断", "左手剑", "拳掌增益",
		"剑法增益", "刀法增益", "奇门增益", "锐眼",
	];
	public List<string> EnemyRandomTalentCrazy3Ids { get; init; } = [
		"刀封印", "剑封印", "奇门封印", "拳掌封印", "清心", "哀歌", "幽居", "金刚",
		"嗜血狂魔", "清风", "御风", "轻功高超", "瘸子",
	];
	public List<string> LegendFemaleVoiceSfxIds { get; init; } = [
		"音效.女", "音效.女2", "音效.女3", "音效.女4",
	];
	public List<string> LegendMaleVoiceSfxIds { get; init; } = [
		"音效.男", "音效.男2", "音效.男3", "音效.男4", "音效.男5", "音效.男-哼",
	];
	public List<string> LegendEffectSfxIds { get; init; } = [
		"音效.内功攻击4", "音效.打雷", "音效.奥义1", "音效.奥义2",
		"音效.奥义3", "音效.奥义4", "音效.奥义5", "音效.奥义6",
	];
	public List<string> ZhenlongWeaponRewardIds { get; init; } = [
		"真.天龙宝剑", "玄铁剑", "冷月宝刀", "被诅咒的木刀", "真.倚天剑",
		"真.屠龙刀", "真.打狗棒", "真.灭仙爪", "打狗棒",
	];
	public List<string> ZhenlongArmorRewardIds { get; init; } = [
		"黄金重甲", "幽梦衣", "霓裳羽衣", "岳飞的重铠", "千变魔女的披风",
		"华裳", "乌蚕衣", "三清袍",
	];
	public List<string> ZhenlongAccessoryRewardIds { get; init; } = [
		"橙色灯戒", "铂金戒指", "蓝宝戒指", "水晶护符", "魔神信物", "神奇戒指",
	];
	public List<string> InitialPartyCharacterIds { get; init; } = ["主角"];
}

public sealed record EquipmentRandomAffixCountWeight(int Count, int Weight);

public enum ItemRequirementStatSource
{
	Final,
	Base,
}
