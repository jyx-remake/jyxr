using Game.Core.Battle;
using Game.Presentation.Battle;
using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Battle;

internal sealed class BattleBoardController(
    BattleBoardView board,
    BattlePresenter presenter,
    int playerTeam,
    Func<BattleState?> stateProvider,
    Func<IReadOnlyDictionary<GridPosition, int>> reachablePositionsProvider,
    Action<IReadOnlyList<BattleBoardUnitVisual>>? onUnitsCommitted = null)
{
    private const int CellWidth = 144;
    private const int CellHeight = 144;
    private readonly Dictionary<string, AnimationLibrary> _animations = new(StringComparer.Ordinal);
    private static readonly Color DefaultCellColor = new(0.2f, 0.2f, 0.2f, 0.2f);
    private static readonly Color MoveColor = new(0.2f, 0.6f, 1f, 0.35f);
    private static readonly Color ActingColor = new(1f, 1f, 0.2f, 0.5f);
    private static readonly Color PlayerColor = new(0.2f, 1f, 0.2f, 0.25f);
    private static readonly Color EnemyColor = new(1f, 0.2f, 0.2f, 0.25f);
    private static readonly Color TargetColor = new(1f, 0.95f, 0.55f, 0.8f);
    private static readonly Color PossibleImpactColor = new(0.2f, 0.2f, 0.2f, 0.5f);
    private static readonly Color ActualImpactColor = new(1f, 0.3f, 0.2f, 1f);
    public async Task PrepareUnitsAsync(BattleState state, BattleRuntimeScope scope, Action<int> reportReady)
    {
        var tree = board.GetTree();
        var models = new Queue<string>(state.Units.Select(u => AssetResolver.ResolveCharacterModelId(u.Character))
            .OfType<string>().Where(id => !string.IsNullOrWhiteSpace(id)).Distinct());
        var portraits = new Queue<string>(state.Units.Select(u => u.Character.Portrait)
            .OfType<string>().Where(id => !string.IsNullOrWhiteSpace(id)).Distinct());

        var total = models.Count + portraits.Count + state.Units.Count;
        var ready = 0;
        void Advance() => reportReady(++ready * 100 / total);

        // Bounded workers resume on Godot's main thread. Drain in-flight loads on cancellation.
        async Task LoadModels()
        {
            while (scope.IsCurrent() && models.TryDequeue(out var model))
            {
                var animation = await AssetResolver.PrepareCombatantAnimationAsync(model, tree);
                scope.Check();
                if (animation is not null) _animations[model] = animation;
                Advance();
            }
        }

        async Task LoadPortraits()
        {
            while (scope.IsCurrent() && portraits.TryDequeue(out var portrait))
            {
                await AssetResolver.PrepareExternalTextureAsync(portrait, scope.IsCurrent);
                scope.Check();
                Advance();
            }
        }

        async Task CreateViews()
        {
            var start = Time.GetTicksUsec();
            foreach (var unit in state.Units)
            {
                scope.Check();
                board.PrepareUnitView(unit.Id);
                Advance();
                if (Time.GetTicksUsec() - start < 5000) continue;
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                start = Time.GetTicksUsec();
            }
        }

        await Task.WhenAll(LoadModels(), LoadModels(), LoadModels(), LoadPortraits(), LoadPortraits(), CreateViews());
        scope.Check();
    }

    private AnimationLibrary? GetAnimation(BattleUnit unit)
    {
        var model = AssetResolver.ResolveCharacterModelId(unit.Character);
        if (model is null) return null;
        if (_animations.TryGetValue(model, out var cached)) return cached;
        var animation = AssetResolver.LoadCombatantAnimation(model);
        if (animation is not null) _animations[model] = animation;
        return animation;
    }

    public void Commit(BattleInteractionState interaction)
    {
        var state = stateProvider();
        if (state is null) return;

        RefreshUnits(state);
        RenderInteraction(interaction);
    }

    public void RenderInteraction(BattleInteractionState interaction)
    {
        var state = stateProvider();
        if (state is null) return;
        var highlights = ResolveHighlights(state, interaction);
        var cells = presenter.CreateCells(state, board.PresentedUnitPositions)
            .Select(cell => new BattleBoardCellVisual(
                cell.Position,
                cell.Label,
                ResolveCellColor(cell, highlights),
                CanClick(cell.Position, highlights),
                HasOverlay(cell, highlights)))
            .ToArray();
        board.RenderGrid(state.Grid.Width, state.Grid.Height, CellWidth, CellHeight, 6, cells);
    }

    private void RefreshUnits(BattleState state)
    {
        var visuals = CaptureUnits(state);
        board.RenderUnits(visuals);
        onUnitsCommitted?.Invoke(visuals);
    }

    internal BattleBoardUnitVisual[] CaptureUnits(BattleState state, IReadOnlySet<string>? ids = null)
    {
        var actingUnitId = state.CurrentAction?.ActingUnitId;
        return state.Units.Where(unit => ids == null || ids.Contains(unit.Id)).Select(unit => new BattleBoardUnitVisual(
            unit.Id,
            unit.Character.Name,
            unit.Position,
            unit.Facing,
            GetAnimation(unit),
            unit.Id == actingUnitId,
            unit.IsAlive,
            unit.Team == playerTeam,
            unit.Hp,
            unit.MaxHp,
            unit.Mp,
            unit.MaxMp,
            unit.Rage,
            unit.RageLimit,
            (int)Math.Round(unit.ActionGauge, MidpointRounding.AwayFromZero),
            AssetResolver.LoadTexture(unit.Character.Portrait),
            unit.ActiveBuffs.Select(static buff => new BattleBoardBuffVisual(
                buff.Definition.Name, buff.Definition.IsDebuff, buff.Level, buff.RemainingTurns)).ToArray()))
            .ToArray();
    }

    private Highlights ResolveHighlights(BattleState state, BattleInteractionState interaction)
    {
        var actingUnit = BattlePresenter.TryGetActingUnit(state);
        if (actingUnit is null) return Highlights.Empty;
        return interaction.Kind switch
        {
            BattleFlowStateKind.SelectingMove => new Highlights(
                move: reachablePositionsProvider().Keys.ToHashSet()),
            BattleFlowStateKind.SelectingSkillTarget when interaction.SelectedSkill is { } skill =>
                ResolveSkillHighlights(state, actingUnit, skill, interaction.HoveredPosition),
            BattleFlowStateKind.SelectingItemTarget => new Highlights(items: ResolveItemTargets(state, actingUnit)),
            _ => Highlights.Empty,
        };
    }

    private static Highlights ResolveSkillHighlights(
        BattleState state,
        BattleUnit unit,
        SkillInstance skill,
        GridPosition? hoveredPosition)
    {
        var castSize = BattleSkillTargeting.ResolveEffectiveCastSize(unit, skill);
        var impactSize = BattleSkillTargeting.ResolveEffectiveImpactSize(unit, skill);
        var targets = BattleSkillTargeting.LegalTargets(state, unit, skill, unit.Position, castSize, impactSize, out _);
        var possible = targets.SelectMany(target => BattleEngine.GetImpactPositions(
                unit.Position, target, skill.ImpactType, impactSize).Where(state.Grid.IsWalkable))
            .ToHashSet();
        var actual = hoveredPosition is { } hovered && targets.Contains(hovered)
            ? BattleEngine.GetImpactPositions(unit.Position, hovered, skill.ImpactType, impactSize)
                .Where(state.Grid.IsWalkable).ToHashSet()
            : [];
        return new Highlights(skill: targets, possible: possible, actual: actual);
    }

    private static IReadOnlySet<GridPosition> ResolveItemTargets(BattleState state, BattleUnit unit) =>
        !unit.HasTrait(TraitId.CanUseItemOnAlly)
            ? new HashSet<GridPosition> { unit.Position }
            : state.Units.Where(candidate => candidate.IsAlive && candidate.Team == unit.Team &&
                    candidate.Position.ManhattanDistanceTo(unit.Position) <= 2)
                .Select(static candidate => candidate.Position).ToHashSet();

    private static bool CanClick(GridPosition position, Highlights value) =>
        value.Move.Contains(position) || value.Skill.Contains(position) || value.Items.Contains(position);

    private static Color ResolveCellColor(BattleCellView cell, Highlights value)
    {
        if (value.Actual.Contains(cell.Position)) return ActualImpactColor;
        if (value.Skill.Contains(cell.Position)) return TargetColor;
        if (cell.IsActing) return ActingColor;
        if (value.Move.Contains(cell.Position)) return MoveColor;
        if (value.Items.Contains(cell.Position)) return TargetColor;
        if (cell.HasUnit) return cell.IsPlayerUnit ? PlayerColor : EnemyColor;
        return value.Possible.Contains(cell.Position) ? PossibleImpactColor : DefaultCellColor;
    }

    private static bool HasOverlay(BattleCellView cell, Highlights value) =>
        cell.HasUnit || cell.IsActing || value.Move.Contains(cell.Position) || value.Items.Contains(cell.Position) ||
        value.Skill.Contains(cell.Position) || value.Possible.Contains(cell.Position) || value.Actual.Contains(cell.Position);

    private sealed record Highlights(
        IReadOnlySet<GridPosition>? move = null,
        IReadOnlySet<GridPosition>? skill = null,
        IReadOnlySet<GridPosition>? possible = null,
        IReadOnlySet<GridPosition>? actual = null,
        IReadOnlySet<GridPosition>? items = null)
    {
        public static Highlights Empty { get; } = new();
        public IReadOnlySet<GridPosition> Move { get; } = move ?? new HashSet<GridPosition>();
        public IReadOnlySet<GridPosition> Skill { get; } = skill ?? new HashSet<GridPosition>();
        public IReadOnlySet<GridPosition> Possible { get; } = possible ?? new HashSet<GridPosition>();
        public IReadOnlySet<GridPosition> Actual { get; } = actual ?? new HashSet<GridPosition>();
        public IReadOnlySet<GridPosition> Items { get; } = items ?? new HashSet<GridPosition>();
    }
}
