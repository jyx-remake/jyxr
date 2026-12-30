using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

public sealed class SessionFlowService
{
    private readonly RoundStartRule _startRound = ProgressionRules.StartRound;

    private readonly GameSession _session;
    private readonly NewGameStateFactory _newGameStateFactory;

    public SessionFlowService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        if (session.RuntimeServices.TryGet<RoundStartRule>(out var rule)) _startRound = rule;
        _newGameStateFactory = new NewGameStateFactory(
            session.ContentRepository,
            session.Config,
            profileProvider: () => session.Profile);
    }

    private GameConfig Config => _session.Config;
    private IContentRepository ContentRepository => _session.ContentRepository;
    private GameState State => _session.State;

    public void StartNewGame()
    {
        _session.PlayTimeService.Stop();
        ReplaceState(_newGameStateFactory.Create(Config.InitialPartyCharacterIds));
        _session.PlayTimeService.ResetInterval();
        _session.ProfileService.RecordRoundReached(State.Adventure.Round);
    }

    public void RestartCurrentRound()
    {
        StartRound(restart: true);
    }

    public void StartNextRound()
    {
        StartRound(restart: false);
    }

    public async ValueTask<StoryCommandResult> EndAsync(
        StoryOutcome outcome,
        IRuntimeHost host,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var state = State;
        if (_session.Execution.IsTerminal && outcome != StoryOutcome.MainMenu)
        {
            return StoryCommandResult.End(_session.Execution.GetOutcome(state));
        }

        _session.Execution.End(outcome);
        switch (outcome)
        {
            case StoryOutcome.Defeated:
                _session.ProfileService.AddDeaths();
                await host.GameOverAsync(cancellationToken);
                break;
            case StoryOutcome.GameCompleted:
                _session.ProfileService.RecordCompletion(state.Adventure.Round);
                await host.GameCompleteAsync(cancellationToken);
                break;
            case StoryOutcome.MainMenu:
                await host.MainMenuAsync(cancellationToken);
                break;
        }
        return StoryCommandResult.End(_session.Execution.GetOutcome(state));
    }

    private void StartRound(bool restart)
    {
        var plan = _startRound(State.Adventure.Round, restart);
        int round = plan.Round;
        if (round < 1 || plan.Silver < 0 || (restart && round != State.Adventure.Round))
            throw new InvalidOperationException("Invalid round start plan.");
        _session.PlayTimeService.Checkpoint();
        var lastTrialCount = plan.CarryTrialCount ? State.SpecialBattle.TrialCompletedCharacterIds.Count : 0;
        var carriedChest = plan.CarryChest ? State.Chest.Clone(ContentRepository) : new ChestState();
        var nextState = _newGameStateFactory.Create(
            Config.InitialPartyCharacterIds,
            round,
            carriedChest);
        if (plan.Silver > 0) nextState.Currency.AddSilver(plan.Silver);
        nextState.SetPlayTimeSeconds(State.PlayTimeSeconds);
        nextState.Story.SetVariable("last_trial_count", ExpressionValue.FromNumber(lastTrialCount));

        ReplaceState(nextState);
        _session.ProfileService.RecordRoundReached(round);
    }

    private void ReplaceState(GameState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _session.ReplaceState(state);
        _session.Events.Publish(new SaveLoadedEvent());
    }
}
