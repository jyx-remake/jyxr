using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Story;

namespace Game.Application.Mods;

public interface IModInteraction
{
    ValueTask<bool> DialogueAsync(
        string speaker,
        string text,
        CancellationToken cancellationToken = default);
    ValueTask<int?> SelectOptionAsync(
        string promptText,
        IReadOnlyList<string> options,
        string? speaker = null,
        ChoiceStyle style = ChoiceStyle.Regular,
        bool allowCancel = false,
        CancellationToken cancellationToken = default);
    ValueTask<CharacterInstance?> SelectPartyMemberAsync(
        string title,
        Func<CharacterInstance, PartyMemberCandidate>? candidateSelector = null,
        bool includeFollowers = false,
        bool useExecutionItemTarget = false,
        string hint = "",
        CancellationToken cancellationToken = default);
    ValueTask<InventoryEntry?> SelectInventoryEntryAsync(
        string title,
        Func<InventoryEntry, bool>? predicate = null,
        string hint = "",
        string emptyText = "没有符合条件的物品。",
        string confirmLabel = "选择",
        CancellationToken cancellationToken = default);
    ValueTask<InventoryEntry?> SelectInventoryEntryFromAsync(
        InventoryEntrySelectionRequest request,
        IReadOnlyCollection<InventoryEntry>? liveContainer = null,
        CancellationToken cancellationToken = default);
    ValueTask<string?> PromptTextAsync(
        TextInputRequest request,
        CancellationToken cancellationToken = default);
    ValueTask<int?> PromptIntegerAsync(
        IntegerInputRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class ModQueries(GameSession session)
{
    public IContentRepository Content => session.ContentRepository;
    public bool IsRefinable(EquipmentSlotType slot) => session.Config.FindSlot(slot)?.Refinable == true;
    public int Round => session.State.Adventure.Round;
    public IReadOnlyList<InventoryEntry> Items => session.State.Inventory.Entries.ToArray();
    public IReadOnlyList<CharacterInstance> Departed => session.State.Party.Reserves
        .Where(m => session.State.Party.WasMember(m.Id) || session.State.Party.WasFollower(m.Id)).ToArray();
    public bool StoryCompleted(string id) => session.State.Story.IsStoryCompleted(id);
}

public sealed class ModStoryCommandContext : IModInteraction
{
    private readonly GameSession Session;
    private readonly IRuntimeHost Host;
    private readonly StoryExecutionContext ExecutionContext;
    private readonly AsyncLocal<Invocation?> _invocation = new();

    private sealed class Invocation(GameState origin, Action restore) : IDisposable
    {
        public GameState? State { get; private set; } = origin;
        public void Dispose()
        {
            State = null;
            restore();
        }
    }

    internal IDisposable BeginCommand(GameState state)
    {
        var previous = _invocation.Value;
        return _invocation.Value = new Invocation(state, () => _invocation.Value = previous);
    }

    internal ModStoryCommandContext(GameSession session, IRuntimeHost host, StoryExecutionContext executionContext)
    {
        Session = session;
        Host = host;
        ExecutionContext = executionContext;
        Query = new(session);
    }

    public ModQueries Query { get; }
    public IModInteraction Interaction => this;
    public bool IsCurrent => _invocation.Value?.State is { } state && IsCurrentState(state);
    private GameSession Active => IsCurrent ? Session : throw new InvalidOperationException("Story command scope expired.");
    public IRandomService Random => Active.RandomService;
    public InventoryService Inventory => Active.InventoryService;
    public EquipmentAffixService Affixes => Active.EquipmentAffixService;
    public ItemTransactionService Transactions => Active.ItemTransactions;
    public ChestService Chest => Active.ChestService;
    public ItemUseService Items => Active.ItemUseService;

    public void ChangeSilver(int amount)
    {
        Active.State.Currency.ChangeSilver(amount);
        Session.Events.Publish(new CurrencyChangedEvent());
    }

    public void RemoveTalent(CharacterInstance role, string id) => Active.CharacterService.RemoveTalent(role, id);

    public void Recall(CharacterInstance role)
    {
        var party = Active.State.Party;
        if (!party.Reserves.Contains(role)) return;
        if (party.WasMember(role.Id)) Session.PartyService.Join(role.Id, role.Definition.Id);
        else if (party.WasFollower(role.Id)) Session.PartyService.Follow(role.Id, role.Definition.Id);
    }

    private bool IsCurrentState(GameState state) =>
        ReferenceEquals(Session.State, state) && !Session.Execution.IsTerminal;

    public bool TryGetExecutionTargetCharacter(
        out CharacterInstance character,
        bool includeFollowers = false)
    {
        if (ExecutionContext.Variables.TryGetValue(ItemUseService.ItemTargetCharacterIdVariable, out var targetValue)
            && targetValue.Kind == ExpressionValueKind.String
            && !string.IsNullOrWhiteSpace(targetValue.Text))
        {
            var candidates = includeFollowers ? Session.State.Party.GetActiveMembers() : Session.State.Party.Members;
            var match = candidates.FirstOrDefault(member => string.Equals(member.Id, targetValue.Text, StringComparison.Ordinal));
            if (match is not null)
            {
                character = match;
                return true;
            }
        }

        character = null!;
        return false;
    }

    public async ValueTask<bool> DialogueAsync(
        string speaker,
        string text,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(speaker);
        ArgumentNullException.ThrowIfNull(text);
        var state = Session.State;
        try
        {
            await Host.DialogueAsync(new DialogueContext(speaker, text), cancellationToken);
        }
        catch (OperationCanceledException) when (!ReferenceEquals(Session.State, state))
        {
            return false;
        }

        if (!IsCurrentState(state))
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return true;
    }

    public async ValueTask<int?> SelectOptionAsync(
        string promptText,
        IReadOnlyList<string> options,
        string? speaker = null,
        ChoiceStyle style = ChoiceStyle.Regular,
        bool allowCancel = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(promptText);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Count == 0 && !allowCancel)
        {
            throw new ArgumentException("Options cannot be empty when cancellation is disabled.", nameof(options));
        }

        var state = Session.State;
        int? selectedIndex;
        try
        {
            selectedIndex = await Host.SelectOptionAsync(
                new OptionSelectionRequest(promptText, options, speaker, style, allowCancel),
                cancellationToken);
        }
        catch (OperationCanceledException) when (!ReferenceEquals(Session.State, state))
        {
            return null;
        }

        if (!IsCurrentState(state))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (selectedIndex is null)
        {
            return null;
        }

        if (selectedIndex.Value < 0 || selectedIndex.Value >= options.Count)
        {
            throw new InvalidOperationException(
                $"Option selection index {selectedIndex.Value} is out of range for {options.Count} options.");
        }

        return selectedIndex.Value;
    }

    public async ValueTask<CharacterInstance?> SelectPartyMemberAsync(
        string title,
        Func<CharacterInstance, PartyMemberCandidate>? candidateSelector = null,
        bool includeFollowers = false,
        bool useExecutionItemTarget = false,
        string hint = "",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (useExecutionItemTarget && TryGetExecutionTargetCharacter(out var executionTarget, includeFollowers))
        {
            if (candidateSelector is null || candidateSelector(executionTarget).IsEnabled)
            {
                return executionTarget;
            }
        }

        var state = Session.State;
        var members = includeFollowers ? state.Party.GetActiveMembers() : state.Party.Members;
        var candidates = members
            .Select(member => candidateSelector?.Invoke(member) ?? new PartyMemberCandidate(member))
            .ToArray();
        if (candidates.Length == 0 || !candidates.Any(static candidate => candidate.IsEnabled))
        {
            return null;
        }

        CharacterInstance? selected;
        try
        {
            selected = await Host.SelectPartyMemberAsync(
                new PartyMemberSelectionRequest(title, candidates, hint),
                cancellationToken);
        }
        catch (OperationCanceledException) when (!ReferenceEquals(Session.State, state))
        {
            return null;
        }

        if (!IsCurrentState(state))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (selected is null)
        {
            return null;
        }

        var matchedCandidate = candidates.FirstOrDefault(candidate => ReferenceEquals(candidate.Character, selected));
        if (matchedCandidate is null || !matchedCandidate.IsEnabled)
        {
            throw new InvalidOperationException("Party member selection returned an invalid or disabled candidate.");
        }

        var currentMembers = includeFollowers ? Session.State.Party.GetActiveMembers() : Session.State.Party.Members;
        return currentMembers.Contains(selected) ? selected : null;
    }

    public async ValueTask<InventoryEntry?> SelectInventoryEntryAsync(
        string title,
        Func<InventoryEntry, bool>? predicate = null,
        string hint = "",
        string emptyText = "没有符合条件的物品。",
        string confirmLabel = "选择",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var entries = predicate is null
            ? Session.State.Inventory.Entries.ToArray()
            : Session.State.Inventory.Entries.Where(predicate).ToArray();
        return await SelectInventoryEntryFromAsync(
            new InventoryEntrySelectionRequest(title, entries, hint, emptyText, confirmLabel),
            Session.State.Inventory.Entries,
            cancellationToken);
    }

    public async ValueTask<InventoryEntry?> SelectInventoryEntryFromAsync(
        InventoryEntrySelectionRequest request,
        IReadOnlyCollection<InventoryEntry>? liveContainer = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Entries.Count == 0)
        {
            return null;
        }

        var state = Session.State;
        InventoryEntry? selected;
        try
        {
            selected = await Host.SelectInventoryEntryAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (!ReferenceEquals(Session.State, state))
        {
            return null;
        }

        if (!IsCurrentState(state))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (selected is null)
        {
            return null;
        }

        if (!request.Entries.Contains(selected))
        {
            throw new InvalidOperationException("Inventory entry selection returned an entry outside the candidate list.");
        }

        if (liveContainer is not null && !liveContainer.Contains(selected))
        {
            return null;
        }

        return selected;
    }

    public async ValueTask<string?> PromptTextAsync(
        TextInputRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var state = Session.State;
        string? text;
        try
        {
            text = await Host.PromptTextAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (!ReferenceEquals(Session.State, state))
        {
            return null;
        }

        if (!IsCurrentState(state))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (text is null)
        {
            return null;
        }

        if (!request.AllowEmpty && string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException("Text input returned an empty value when non-empty text was required.");
        }

        return text;
    }

    public async ValueTask<int?> PromptIntegerAsync(
        IntegerInputRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.MinValue > request.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Integer input MinValue cannot exceed MaxValue.");
        }

        var state = Session.State;
        int? value;
        try
        {
            value = await Host.PromptIntegerAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (!ReferenceEquals(Session.State, state))
        {
            return null;
        }

        if (!IsCurrentState(state))
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (value is null)
        {
            return null;
        }

        if (value.Value < request.MinValue || value.Value > request.MaxValue)
        {
            throw new InvalidOperationException(
                $"Integer input value {value.Value} is outside allowed range [{request.MinValue}, {request.MaxValue}].");
        }

        return value.Value;
    }
}
