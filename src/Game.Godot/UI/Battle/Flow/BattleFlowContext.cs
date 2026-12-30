using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;
using Game.Presentation.Battle;
using GameRoot = Game.Godot.Game;

namespace Game.Godot.UI.Battle;

internal sealed class BattleFlowContext : IBattleFlowContext
{
	private readonly BattleScreen _screen;
	private readonly IBattleAgent _battleAgent;
	private bool _surrenderRequested;

	public BattleFlowContext(BattleScreen screen, BattleState state)
	{
		_screen = screen ?? throw new ArgumentNullException(nameof(screen));
		State = state ?? throw new ArgumentNullException(nameof(state));
		Engine = new BattleEngine(
			random: GameRoot.Session.RandomService,
			buffResolver: buffId => GameRoot.ContentRepository.GetBuff(buffId),
			legendSkillsProvider: startSkillId => GameRoot.ContentRepository.GetLegendSkillsFor(startSkillId),
			skillMaxLevelResolver: GameRoot.SkillMaxLevelPolicy.GetMaxLevel,
			characterGrowTemplateResolver: character =>
				GameRoot.ContentRepository.GetGrowTemplate(
					character.GrowTemplateId ?? CharacterExperienceProgression.DefaultGrowTemplateId),
			characterMaxLevelResolver: _ => GameRoot.Config.MaxLevel,
			battleExperienceEligibilityResolver: unit => unit.Team == PlayerTeam);
		var agentFactory = GameRoot.Session.RuntimeServices.GetRequired<IBattleAgentFactory>();
		_battleAgent = screen.Scope.Own(agentFactory.Create(new BattleAgentCreationContext(
			Engine,
			State,
			GameRoot.ContentRepository,
			GameRoot.SkillMaxLevelPolicy.GetMaxLevel,
			GameRoot.State.Story.Fields)));
		_screen.BindState(State);
	}

	public BattleState State { get; }
	public BattleEngine Engine { get; }
	public BattleAutomation Automation { get; private set; } = new(
		GameRoot.UserSettings.Current.AutoBattle,
		GameRoot.UserSettings.Current.AutoContinuous);
	public bool IsAutoBattleEnabled => Automation.IsAutomated;
	public bool IsSurrenderRequested => _surrenderRequested;
	public int PlayerTeam => GameRoot.Config.BattlePlayerTeam;

	public BattleUnit? ActingUnit => BattlePresenter.TryGetActingUnit(State);

	public void StartBattle()
	{
		var result = Engine.StartBattle(State);
		_screen.AppendMessages(result.Messages);
	}

	public void RenderInteraction(BattleInteractionState interaction) =>
		_screen.RenderInteraction(interaction);

	public void CommitBattleStateToView(BattleInteractionState interaction) =>
		_screen.CommitBattleStateToView(interaction);

	public void BeginActionPresentation(BattleInteractionState interaction) =>
		_screen.BeginActionPresentation(interaction);

	public void SetAutomation(BattleAutomation automation)
	{
		var previous = Automation;
		Automation = automation;
		_screen.AppendLog(automation switch
		{
			{ Continuous: true } => "已开启连播自动战斗。",
			{ AutoBattle: true } when previous.Continuous => "已恢复普通自动战斗。",
			{ AutoBattle: true } => "已开启自动战斗。",
			_ when previous.Continuous => "已恢复手动战斗。",
			_ => "已关闭自动战斗。",
		});
		_screen.OnAutomationChanged(automation);
	}

	public void RequestSurrender()
	{
		if (_surrenderRequested)
		{
			return;
		}

		_surrenderRequested = true;
		Automation = Automation with { Continuous = false };
		_screen.AppendLog("我方选择投降。");
		_screen.OnAutomationChanged(Automation);
	}

	public IReadOnlyDictionary<GridPosition, int> GetReachablePositions()
	{
		var actingUnit = ActingUnit;
		return actingUnit is null
			? new Dictionary<GridPosition, int>()
			: Engine.GetReachablePositions(State, actingUnit.Id);
	}

	public async Task<BattleUnit> AdvanceTimelineToNextActionAsync()
	{
		var previousTick = State.Tick;
		var result = Engine.AdvanceUntilNextAction(State);
		var actor = result.Value ?? throw new InvalidOperationException("Timeline command returned no acting unit.");
		await _screen.PaceTurnAsync(actor.Id, State.Tick - previousTick);
		_screen.AppendMessages(result.Messages);
		return actor;
	}

	public BattleTurnPlan DecideAutomatedTurn(BattleUnit actingUnit) =>
		_battleAgent.Decide(State, actingUnit.Id);

	public void AppendTurnLog(BattleUnit unit, bool isAutomated)
	{
		var text = isAutomated && unit.Team == PlayerTeam
			? $"轮到 {unit.Character.Name} 自动行动。"
			: $"轮到 {unit.Character.Name} 行动。";
		_screen.AppendLog(text);
	}

	public void AppendLog(string text) => _screen.AppendLog(text);

	public async Task<bool> ExecuteMoveAsync(BattleUnit actingUnit, GridPosition destination)
	{
		var origin = actingUnit.Position;
		var result = Engine.MoveTo(State, actingUnit.Id, destination);
		var movementPath = result.Success && State.CurrentAction is not null
			? State.CurrentAction.MovementTrace.ToArray()
			: Array.Empty<GridPosition>();
		_screen.PresentCommandResult(result);
		if (!result.Success)
		{
			return false;
		}

		await _screen.PlayMoveAsync(actingUnit, origin, movementPath);
		return true;
	}

	public async Task<bool> ExecuteSkillAsync(BattleUnit actingUnit, SkillInstance skill, GridPosition target)
	{
		var result = Engine.CastSkill(State, actingUnit.Id, skill, target);
		if (!result.Success)
		{
			_screen.PresentCommandResult(result);
			return false;
		}

		await _screen.PlaySkillAsync(actingUnit, skill, result);
		return true;
	}

	public bool ExecuteItem(BattleUnit actingUnit, InventoryEntry item, string targetUnitId)
	{
		var result = Engine.UseItem(State, actingUnit.Id, item.Definition, targetUnitId);
		if (result.Success)
		{
			_screen.ApplyActingUnitFacing(actingUnit);
		}
		_screen.PresentCommandResult(result);
		if (!result.Success)
		{
			return false;
		}

		GameRoot.ItemUseService.CommitSuccessfulUse(item);
		return true;
	}

	public async Task<bool> ExecuteRestAsync(BattleUnit actingUnit)
	{
		var result = Engine.Rest(State, actingUnit.Id);
		if (!result.Success)
		{
			_screen.PresentCommandResult(result);
			return false;
		}

		await _screen.PlayRestAsync(actingUnit, result.Messages);
		return true;
	}

	public bool ExecuteEndAction(BattleUnit actingUnit)
	{
		var result = Engine.EndAction(State, actingUnit.Id);
		_screen.PresentCommandResult(result);
		return result.Success;
	}

	public async Task<bool> RollbackMoveAsync(BattleUnit actingUnit)
	{
		if (State.CurrentAction is not
			{ ActingUnitId: var actingUnitId, HasMoved: true, HasCommittedMainAction: false } ||
			!string.Equals(actingUnitId, actingUnit.Id, StringComparison.Ordinal))
		{
			return false;
		}

		var result = Engine.RollbackMove(State, actingUnit.Id);
		_screen.PresentCommandResult(result);
		if (!result.Success)
		{
			return false;
		}

		await _screen.PlayMoveRollbackAsync(actingUnit);
		return true;
	}

	public SkillInstance? ResolveDefaultSkill(BattleUnit actingUnit)
	{
		var options = CreateSkillOptions(actingUnit);
		if (!string.IsNullOrWhiteSpace(actingUnit.LastUsedSkillId))
		{
			var lastUsed = options.FirstOrDefault(view =>
				view.IsAvailable && view.Skill.Id == actingUnit.LastUsedSkillId);
			if (lastUsed is not null)
			{
				return lastUsed.Skill;
			}
		}

		return options.FirstOrDefault(static view => view.IsAvailable)?.Skill;
	}

	public IReadOnlyList<BattleSkillOptionView> CreateSkillOptions(BattleUnit actingUnit) =>
		_screen.Presenter.CreateSkillList(State, Engine, actingUnit);

	public SkillInstance? ResolveSkill(BattleUnit actingUnit, string? skillId)
	{
		if (string.IsNullOrWhiteSpace(skillId))
		{
			return null;
		}

		return BattleSkillCatalog.CollectSelectableSkills(actingUnit)
			.FirstOrDefault(skill => string.Equals(skill.Id, skillId, StringComparison.Ordinal));
	}

	public async Task<InventoryEntry?> ShowItemPanelAsync() =>
		await _screen.ShowItemPanelAsync();

	public void ShowStatusPanel() => _screen.ShowStatusPanel();

	public bool TryGetBattleResult(out bool isWin)
	{
		if (_surrenderRequested)
		{
			isWin = false;
			return true;
		}

		var outcome = BattleOutcomeEvaluator.Evaluate(State);
		if (outcome.Kind == BattleOutcomeKind.Ongoing)
		{
			isWin = false;
			return false;
		}

		isWin = outcome.Kind == BattleOutcomeKind.Winner && outcome.WinningTeam == PlayerTeam;
		return true;
	}

	public Task CompleteBattleAsync(bool isWin) => _screen.ShowBattleEndedAsync(isWin);
}
