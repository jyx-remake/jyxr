using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Core.Persistence;

namespace Game.Application;

public sealed class SaveGameService
{
	private readonly GameSession _session;
	private readonly IDiagnosticLogger _logger;

	public SaveGameService(GameSession session, IDiagnosticLogger? logger = null)
	{
		_session = session;
		_logger = logger ?? NullDiagnosticLogger.Instance;
	}

	private GameState State => _session.State;
	internal bool IsRestoring { get; private set; }
	private IContentRepository ContentRepository => _session.ContentRepository;

	public SaveGame CreateSave()
	{
		if (!_session.Execution.CanSave)
		{
			throw new InvalidOperationException("当前流程尚未回到可存档状态。");
		}
		return CaptureSave();
	}

	internal SaveGame CaptureSave()
	{
		_session.PlayTimeService.Checkpoint();
		var saveGame = SaveGame.Create(
			State.Adventure,
			State.Party,
			State.Inventory,
			State.Chest,
			State.EquipmentInstanceFactory,
			State.Currency,
			State.Clock,
			State.Location,
			State.MapEventProgress,
			State.WorldTriggers,
			State.Story,
			State.Journal,
			State.Shop,
			State.SpecialBattle,
			State.MiniGame,
			State.PlayTimeSeconds);
		_logger.Info($"Created save game with {saveGame.Characters.Count} character(s).");
		return saveGame;
	}

	public void LoadSave(SaveGame saveGame)
	{
		RestoreState(saveGame);
		_session.Events.Publish(new SaveLoadedEvent());
		_logger.Info($"Loaded save game with {saveGame.Characters.Count} character(s).");
	}

	internal void RestoreState(SaveGame saveGame)
	{
		ArgumentNullException.ThrowIfNull(saveGame);
		_session.PlayTimeService.Stop();

		var adventure = saveGame.RestoreAdventureState();
		var characters = saveGame.RestoreCharacters(ContentRepository, _session.Config);
		var party = saveGame.RestoreParty(characters);
		var inventory = saveGame.RestoreInventory(ContentRepository);
		var chest = saveGame.RestoreChestState(ContentRepository);
		var equipmentInstanceFactory = saveGame.RestoreEquipmentInstanceFactory();
		var currency = saveGame.RestoreCurrency();
		var clock = saveGame.RestoreClock();
		var location = saveGame.RestoreLocation();
		var mapEventProgress = saveGame.RestoreMapEventProgress();
		var story = saveGame.RestoreStoryState();
		var worldTriggers = saveGame.RestoreWorldTriggerState();
		var shop = saveGame.RestoreShopState();
		var journal = saveGame.RestoreJournal();
		var specialBattle = saveGame.RestoreSpecialBattleState();
		var miniGame = saveGame.RestoreMiniGameState();
		var state = new GameState();
		state.SetAdventure(adventure);
		state.SetParty(party);
		state.SetInventory(inventory);
		state.SetChest(chest);
		state.SetEquipmentInstanceFactory(equipmentInstanceFactory);
		state.SetCurrency(currency);
		state.SetClock(clock);
		state.SetLocation(location);
		state.SetMapEventProgress(mapEventProgress);
		state.SetWorldTriggers(worldTriggers);
		state.SetShop(shop);
		state.SetStory(story);
		state.SetJournal(journal);
		state.SetSpecialBattle(specialBattle);
		state.SetMiniGame(miniGame);
		state.SetPlayTimeSeconds(saveGame.PlayTimeSeconds);
		IsRestoring = true;
		try
		{
			_session.PlayTimeService.Stop();
			_session.ReplaceState(state);
			_session.PlayTimeService.ResetInterval();
			_session.ProfileService.RecordRoundReached(adventure.Round);
		}
		finally
		{
			IsRestoring = false;
		}
	}
}
