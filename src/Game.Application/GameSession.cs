using Game.Core.Engine;
using Game.Application.Mods;
using Game.Core.Abstractions;
using Game.Core.Model;

namespace Game.Application;

public sealed class GameSession
{
    public GameSession(
        GameState initialState,
        IContentRepository contentRepository,
        IDiagnosticLogger? logger = null,
        GameProfile? initialProfile = null,
        GameConfig? config = null,
        IRandomService? randomService = null,
        TimeProvider? timeProvider = null,
        ModRuntimeRegistry? runtimeServices = null)
        : this(initialState, contentRepository, NullRuntimeHost.Instance, logger, initialProfile, config, randomService: randomService, timeProvider: timeProvider, runtimeServices: runtimeServices)
    {
    }

    public GameSession(
        GameState initialState,
        IContentRepository contentRepository,
        Game.Core.Story.IRuntimeHost storyRuntimeHost,
        IDiagnosticLogger? logger = null,
        GameProfile? initialProfile = null,
        GameConfig? config = null,
        GameSettings? settings = null,
        IRandomService? randomService = null,
        TimeProvider? timeProvider = null,
        ModRuntimeRegistry? runtimeServices = null)
    {
        ArgumentNullException.ThrowIfNull(initialState);
        ArgumentNullException.ThrowIfNull(contentRepository);
        ArgumentNullException.ThrowIfNull(storyRuntimeHost);
        State = initialState;
        Profile = initialProfile ?? new GameProfile();
        Settings = settings ?? new GameSettings();
        ContentRepository = contentRepository;
        RuntimeServices = runtimeServices ?? ModRuntimeRegistry.CreateDefault();
        Config = RuntimeServices.ResolveConfig(config ?? new GameConfig());
        BindGrowth(initialState);
        DiagnosticLogger = logger ?? NullDiagnosticLogger.Instance;
        RandomService = randomService ?? SharedRandomService.Instance;
        GameExpressionSymbols.ValidateDynamicVariables(initialState, StoryExecutionContext.Empty);
        SkillMaxLevelPolicy = new SkillMaxLevelPolicy(this);
        CharacterResourceLimitPolicy = new CharacterResourceLimitPolicy(this);
        PlayTimeService = new PlayTimeService(this, timeProvider);
        SaveGameService = new SaveGameService(this, DiagnosticLogger);
        Execution = new SessionExecutionService(this);
        ProfileService = new ProfileService(this, DiagnosticLogger);
        SessionFlowService = new SessionFlowService(this);
        PartyService = new PartyService(this);
        InventoryService = new InventoryService(this);
        ChestService = new ChestService(this);
        ItemTransactions = new(this);
        CharacterService = new CharacterService(this);
        ItemUseService = new ItemUseService(this);
        RewardGrantService = new RewardGrantService(this);
        ShopService = new ShopService(this);
        EquipmentAffixService = new EquipmentAffixService(this);
        EquipmentRefinementService = new EquipmentRefinementService(this);
        BattleService = new BattleService(this);
        SpecialBattleService = new SpecialBattleService(this);
        MiniGameService = new MiniGameService(this);
        WorldTriggerService = new WorldTriggerService(this);
        MapService = new MapService(this);
        StoryTimeKeyExpirationService = new StoryTimeKeyExpirationService(this);
        StoryService = new StoryService(this, storyRuntimeHost);
        initialState.Story.Fields.Validate(contentRepository);
        ModStates = new ModStateService(this);
        ModStates.Prepare(initialState.Story);
        Extensions = new ModExtensionService(this);
        Quests = new QuestService(this);
        Narrative = new NarrativeService(this);
        RuntimeServices.BindFeatures(new(new(Events), Extensions, ModStates));
    }

    public SessionEvents Events { get; } = new();
    public GameState State { get; private set; }
    public GameProfile Profile { get; private set; }
    public GameConfig Config { get; }
    public GameSettings Settings { get; }
    public IContentRepository ContentRepository { get; }
    public ModRuntimeRegistry RuntimeServices { get; }
    public IRandomService RandomService { get; }
    internal IDiagnosticLogger DiagnosticLogger { get; }
    public SkillMaxLevelPolicy SkillMaxLevelPolicy { get; }
    public CharacterResourceLimitPolicy CharacterResourceLimitPolicy { get; }
    public PlayTimeService PlayTimeService { get; }
    public SaveGameService SaveGameService { get; }
    public SessionExecutionService Execution { get; }
    public ProfileService ProfileService { get; }
    public SessionFlowService SessionFlowService { get; }
    public PartyService PartyService { get; }
    public InventoryService InventoryService { get; }
    public ItemTransactionService ItemTransactions { get; }
    public ChestService ChestService { get; }
    public CharacterService CharacterService { get; }
    public ItemUseService ItemUseService { get; }
    public RewardGrantService RewardGrantService { get; }
    public ShopService ShopService { get; }
    public EquipmentAffixService EquipmentAffixService { get; }
    public EquipmentRefinementService EquipmentRefinementService { get; }
    public BattleService BattleService { get; }
    public SpecialBattleService SpecialBattleService { get; }
    public MiniGameService MiniGameService { get; }
    public WorldTriggerService WorldTriggerService { get; }
    public MapService MapService { get; }
    public StoryTimeKeyExpirationService StoryTimeKeyExpirationService { get; }
    public StoryService StoryService { get; }
    public QuestService Quests { get; }
    public NarrativeService Narrative { get; }
    public ModStateService ModStates { get; }
    public ModExtensionService Extensions { get; }

    private void BindGrowth(GameState state)
    {
        foreach (var character in state.Party.GetAllCharacters()) character.BindGrowth(Config.Growth);
    }

    public void ReplaceState(GameState state) => ReplaceState(state, stopPlayTime: false);

    internal void ReplaceState(GameState state, bool stopPlayTime, string slotTitle = "")
    {
        ArgumentNullException.ThrowIfNull(state);
        GameExpressionSymbols.ValidateDynamicVariables(state, StoryExecutionContext.Empty);
        state.Story.Fields.Validate(ContentRepository);
        ModStates.Prepare(state.Story);
        if (stopPlayTime) PlayTimeService.Stop();
        BindGrowth(state);
        State = state;
        SaveGameService.RecordSlot(slotTitle);
        Execution.Reset();
        Extensions.Reset();
        Quests.Reset();
        Narrative.Reset();
    }

    public void ReplaceProfile(GameProfile profile) => Profile = profile;

}
