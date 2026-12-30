namespace Game.Core.Model;

public sealed class GameConfig
{
    [System.Text.Json.Serialization.JsonIgnore]
    public GrowthRules Growth { get; private set; } = GrowthRules.Default;

    internal GameConfig WithGrowth(GrowthRules rules)
    {
        if (Growth == rules) return this;
        var copy = (GameConfig)MemberwiseClone();
        copy.Growth = rules;
        return copy;
    }

    private readonly IReadOnlyList<EquipmentSlotDefinition> _equipmentSlots =
    [
        new(EquipmentSlotType.Weapon, "武器", Refinable: true),
        new(EquipmentSlotType.Armor, "防具", Refinable: true),
        new(EquipmentSlotType.Accessory, "饰品", Refinable: true),
        new(EquipmentSlotType.Book, "经书", Optional: true),
        new(EquipmentSlotType.Title, "称号", Optional: true)
    ];

    public IReadOnlyList<EquipmentSlotDefinition> EquipmentSlots
    {
        get => _equipmentSlots;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            var ids = new HashSet<EquipmentSlotType>();
            foreach (var slot in value)
                if (slot == null || string.IsNullOrWhiteSpace(slot.Id.Id) ||
                    string.IsNullOrWhiteSpace(slot.Name) || !ids.Add(slot.Id))
                    throw new ArgumentException("Equipment slots require a unique ID and a name.");
            _equipmentSlots = value.ToArray();
        }
    }

    public EquipmentSlotDefinition? FindSlot(EquipmentSlotType id) => EquipmentSlots.FirstOrDefault(s => s.Id == id);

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
    public SpecialBattleConfig SpecialBattles { get; init; } = new();
    public TrainingConfig Training { get; init; } = new();
    public RandomEnemyConfig RandomEnemies { get; init; } = new();

	public int MiniGameMaxAttribute { get; init; } = 70;
	public ItemRequirementStatSource ItemRequirementStatSource { get; init; } = ItemRequirementStatSource.Final;
	public bool MaximizeNewPartyCharacterSkills { get; init; } = true;
	public bool IgnoreSkillBookLevelLimit { get; init; }
	public int BaseExternalSkillMaxLevel { get; init; } = 10;
	public int BaseInternalSkillMaxLevel { get; init; } = 10;
	public int AbsoluteSkillMaxLevel { get; init; } = 20;
	private int _battleRageLimit = Character.CharacterInstance.MaxBattleRage;
	public int BattleRageLimit
	{
		get => _battleRageLimit;
		init
		{
			ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
			_battleRageLimit = value;
		}
	}
	public int MaxHpMp { get; init; } = 10000;
	public int MaxHpMpPerRound { get; init; } = 1000;
	public int MaxHpMpPerRoundGrowth { get; init; }
	public int MaxLevel { get; init; } = 30;
	public int BattlePlayerTeam { get; init; } = 1;
	public BattleGridDimensions BattleGrid { get; init; } = BattleGridDimensions.Default;
	public List<GridPosition> BattleBlockedCells { get; init; } = [];
	public BattleBoardMargins BattleBoardMargins { get; init; } = new();
	public double BattleGoldDropChance { get; init; } = 0.005d;
	public double OrdinaryBattleDropChance { get; init; } = 0.1d;
	public double HardModeCanzhangDropRate { get; init; } = 0.015d;
	public double CrazyModeCanzhangDropRate { get; init; } = 0.03d;
	public double CrazyModeCanzhangDropRatePerRound { get; init; } = 0.005d;
	public int? CrazyModeCanzhangBaseRateLastRound { get; init; }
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
	public List<LightnessTrainingRewardTierConfig> LightnessTrainingRewardTiers { get; init; } = [
		new(5, 9, ["特制鸡腿"], "干得不错，奖你一点小礼物。"),
		new(10, 13, ["冬虫夏草", "金丝道袍", "阔剑", "精钢拳套", "金刚杵", "柳叶刀"], "太牛了，少侠我对你的敬意如滔滔江水不绝...一点小礼物，不成敬意。"),
		new(14, 16, ["生生造化丹", "冬虫夏草", "罗汉拳谱", "天山掌法谱", "松风剑法秘籍", "华山剑法秘籍", "三分剑术", "雷震剑法秘籍", "南山刀法谱", "袖箭秘诀", "拂尘秘诀", "蛇鹤八打"], "OMG...少侠我好崇拜你哦。"),
		new(17, 19, ["生生造化丹", "黑玉断续膏", "君子剑", "淑女剑"], "OMG少侠，你真的是人类么？"),
		new(20, 22, ["生生造化丹", "黑玉断续膏", "天王保命丹", "乌蚕衣"], "...你已经是God Like了。"),
		new(23, null, ["生生造化丹", "黑玉断续膏", "天王保命丹", "凌波微步图谱", "天下轻功总诀"], "Oh, S**t！你已经超神了！"),
	];
	public List<string> StrengthTrainingItemIds { get; init; } = [
		"大还丹", "大蟠桃", "冬虫夏草", "九转熊蛇丸", "生生造化丹",
		"柳叶刀", "金丝道袍", "黄金项链", "血刀", "乌蚕衣",
	];
	public List<string> InitialPartyCharacterIds { get; init; } = ["主角"];
}

public sealed record LightnessTrainingRewardTierConfig(
	int MinSeconds,
	int? MaxSeconds,
	IReadOnlyList<string> ItemIds,
	string Dialogue)
{
	public bool Contains(int seconds) =>
		seconds >= MinSeconds &&
		(MaxSeconds is null || seconds <= MaxSeconds.Value);
}

public sealed record BattleBoardMargins(int? Left = null, int? Right = null, int? Top = null, int? Bottom = null);

public sealed record EquipmentRandomAffixCountWeight(int Count, int Weight);

public enum ItemRequirementStatSource
{
	Final,
	Base,
}
