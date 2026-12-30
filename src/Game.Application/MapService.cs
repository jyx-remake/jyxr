using Game.Core.Abstractions;
using Game.Core;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

public sealed class MapService
{
    private readonly GameSession _session;
    private readonly GameConditionExpressionService _conditions;

    public MapService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        _conditions = new GameConditionExpressionService(session);
    }

    private GameState State => _session.State;
    private IContentRepository ContentRepository => _session.ContentRepository;

    public MapEnterResult EnterMap(string mapId) => EnterMapCore(mapId, null);

    public MapEnterResult EnterMap(string mapId, string locationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(locationId);
        return EnterMapCore(mapId, locationId);
    }

    private MapEnterResult EnterMapCore(string mapId, string? locationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mapId);

        var map = ContentRepository.GetMap(mapId);
        MapPosition? currentPosition = null;
        if (locationId is not null)
        {
            if (map.Kind != MapKind.Large)
            {
                throw new InvalidOperationException(
                    $"Map '{map.Id}' is not a large map and cannot be entered at location '{locationId}'.");
            }

            currentPosition = ResolveLocationPosition(map, locationId);
        }
        else if (map.Kind == MapKind.Large)
        {
            currentPosition = State.Location.TryGetLargeMapPosition(map.Id, out var rememberedPosition)
                ? rememberedPosition
                : ResolveDefaultPosition(map);
        }

        _session.BattleService.RestorePartyBattleResources();
        State.Location.ChangeMap(map.Id);
        if (currentPosition is not null)
        {
            State.Location.SetLargeMapPosition(map.Id, currentPosition.Value);
        }

        _session.Events.Publish(new MapChangedEvent(map.Id));
        _session.WorldTriggerService.RequestCheck();

        return GetCurrentMap();
    }

    public MapEnterResult GetCurrentMap()
    {
        var map = ContentRepository.GetMap(State.Location.CurrentMapId);
        return new MapEnterResult
        {
            Map = map,
            HeroPosition = map.Kind == MapKind.Large
                ? State.Location.GetLargeMapPosition(map.Id)
                : null,
            ConsumedTimeSlots = 0,
            Locations = BuildLocations(map),
        };
    }

    private static MapPosition ResolveDefaultPosition(MapDefinition map)
    {
        if (string.IsNullOrWhiteSpace(map.DefaultLocation))
        {
            throw new InvalidOperationException($"Large map '{map.Id}' does not define a default location.");
        }

        return ResolveLocationPosition(map, map.DefaultLocation);
    }

    private static MapPosition ResolveLocationPosition(MapDefinition map, string locationId)
    {
        var location = map.Locations.SingleOrDefault(candidate =>
            string.Equals(candidate.Id, locationId, StringComparison.Ordinal))
            ?? throw new InvalidOperationException(
                $"Large map '{map.Id}' does not contain location '{locationId}'.");
        return location.Position
            ?? throw new InvalidOperationException(
                $"Large map '{map.Id}' location '{location.Id}' does not define a position.");
    }

    public MapInteractionResult InteractWithLocation((string MapId, MapLocationDefinition Location, MapEventDefinition? Event) location)
    {
        if (location.Event is null)
        {
            return new MapInteractionResult
            {
                Command = null,
            };
        }

        if (!_session.Execution.CanSave)
        {
            throw new InvalidOperationException("当前流程尚未结束。");
        }

        var execution = _session.Execution.Begin("map interaction");
        try
        {
            var movement = MoveHeroIfNeeded(location);
            var consumedTimeSlots = movement.ConsumedTimeSlots + 1;
            State.Clock.AdvanceTimeSlots(1);
            _session.Events.Publish(new ClockChangedEvent());

            return new MapInteractionResult
            {
                Command = location.Event.Action,
                Message = location.Event.Description,
                ConsumedTimeSlots = consumedTimeSlots,
                Movement = movement.Result,
                Execution = execution,
                MapEventCompletionKey = location.Event.RepeatMode == RepeatMode.Once
                    ? new MapEventKey(location.MapId, location.Location.Id, location.Event.Id)
                    : null,
            };
        }
        catch
        {
            execution.Dispose();
            throw;
        }
    }

    public int PreviewInteractionConsumedTimeSlots((string MapId, MapLocationDefinition Location, MapEventDefinition? Event) location)
    {
        if (location.Event is null)
        {
            return 0;
        }

        return CalculateMoveConsumedTimeSlots(location.MapId, location.Location) + 1;
    }

    // An out-of-story action can change deterministic locations without authorizing another random draw.
    public MapEnterResult RefreshFieldLocations(MapEnterResult displayed)
    {
        if (!_session.Execution.CanSave || displayed.Map.Id != State.Location.CurrentMapId) return displayed;
        var choices = displayed.Locations.ToDictionary(x => x.Location.Id, x => x.Event);
        var locations = BuildLocations(displayed.Map, choices);
        return locations.SequenceEqual(displayed.Locations) ? displayed : displayed with { Locations = locations };
    }

    private static bool DependsOnFields(MapLocationDefinition location)
    {
        var usesFields = false;
        foreach (var entry in location.Events)
        {
            if (entry.When == null) continue;
            foreach (var call in entry.When.Root.Calls())
            {
                if (call.Name == "chance") return false;
                if (call.Name == "quest_is" || call.Name.StartsWith("field_", StringComparison.Ordinal) ||
                    call.Name.StartsWith("rule_", StringComparison.Ordinal)) usesFields = true;
            }
        }
        return usesFields;
    }

    private IReadOnlyList<(string MapId, MapLocationDefinition Location, MapEventDefinition? Event)> BuildLocations(
        MapDefinition map, IReadOnlyDictionary<string, MapEventDefinition?>? previous = null)
    {
        var locations = new List<(string MapId, MapLocationDefinition Location, MapEventDefinition? Event)>(map.Locations.Count);
        foreach (var location in map.Locations)
        {
            var mapEvent = previous != null && !DependsOnFields(location)
                ? previous.GetValueOrDefault(location.Id) : FindTriggerEvent(map.Id, location);
            if (mapEvent is null &&
                (map.Kind == MapKind.Small ||
                 location.HideWhenNoEvent))
            {
                continue;
            }

            locations.Add((map.Id, location, mapEvent));
        }

        return locations;
    }

    private MapEventDefinition? FindTriggerEvent(string mapId, MapLocationDefinition location)
    {
        foreach (var mapEvent in location.Events)
        {
            if (mapEvent.RepeatMode == RepeatMode.Once &&
                IsOnceEventCompleted(mapId, location.Id, mapEvent.Id))
            {
                continue;
            }

            if (!_conditions.Evaluate(mapEvent.When))
            {
                continue;
            }

            return mapEvent;
        }

        return null;
    }

    private (int ConsumedTimeSlots, MapMovementResult? Result) MoveHeroIfNeeded((string MapId, MapLocationDefinition Location, MapEventDefinition? Event) location)
    {
        var consumedTimeSlots = CalculateMoveConsumedTimeSlots(location.MapId, location.Location);
        if (consumedTimeSlots > 0)
        {
            State.Clock.AdvanceTimeSlots(consumedTimeSlots);
        }

        if (location.Location.Position is { } targetPosition &&
            ContentRepository.GetMap(location.MapId).Kind == MapKind.Large)
        {
            var currentPosition = State.Location.TryGetLargeMapPosition(location.MapId, out var position)
                ? position
                : MapPosition.Zero;
            State.Location.SetLargeMapPosition(location.MapId, targetPosition);
            var movement = currentPosition == targetPosition
                ? null
                : new MapMovementResult(location.MapId, currentPosition, targetPosition);
            return (consumedTimeSlots, movement);
        }

        return (consumedTimeSlots, null);
    }

    private int CalculateMoveConsumedTimeSlots(string mapId, MapLocationDefinition location)
    {
        var map = ContentRepository.GetMap(mapId);
        if (location.Position is not { } targetPosition || map.Kind != MapKind.Large)
        {
            return 0;
        }

        if (!double.IsFinite(map.TravelSpeed) || map.TravelSpeed <= 0d)
        {
            throw new InvalidOperationException($"Large map '{map.Id}' must have a positive travel speed.");
        }

        var currentPosition = State.Location.TryGetLargeMapPosition(mapId, out var position)
            ? position
            : MapPosition.Zero;
        return (int)Math.Floor(currentPosition.DistanceTo(targetPosition) / map.TravelSpeed);
    }

    public async Task<bool> ExecuteInteractionAsync(
        MapInteractionResult interaction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(interaction);
        using var execution = interaction.Execution;
        if (interaction.Command is null || execution is null || execution.Outcome != StoryOutcome.Completed)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, execution.Token);
        await _session.StoryService.CommandDispatcher.ExecuteCallAsync(interaction.Command, cancellation.Token);
        cancellationToken.ThrowIfCancellationRequested();
        if (!CompleteInteraction(interaction))
        {
            return false;
        }

        return ReturnToMap(execution.State,
            $"map interaction command completed: '{interaction.Command.Root.Name}'");
    }

    public bool ReturnToMap(GameState originatingState, string saveReason)
    {
        ArgumentNullException.ThrowIfNull(originatingState);
        ArgumentException.ThrowIfNullOrWhiteSpace(saveReason);
        if (!ReferenceEquals(originatingState, State) || !_session.Execution.CanSave)
        {
            return false;
        }

        _session.BattleService.RestorePartyBattleResources();
        _session.WorldTriggerService.RequestCheck();
        _session.Events.Publish(new MapReturnedEvent(State.Location.CurrentMapId));
        _session.Execution.RequestAutoSave(saveReason);
        return true;
    }

    public bool CompleteInteraction(MapInteractionResult interaction)
    {
        ArgumentNullException.ThrowIfNull(interaction);
        if (interaction.Execution is not { } execution || execution.Outcome != StoryOutcome.Completed)
        {
            return false;
        }

        if (interaction.MapEventCompletionKey is { } eventKey)
        {
            State.MapEventProgress.MarkCompleted(eventKey.MapId, eventKey.LocationId, eventKey.EventId);
        }

        _session.WorldTriggerService.RequestCheck();
        execution.Complete();
        return true;
    }

    private bool IsOnceEventCompleted(string mapId, string locationId, string eventId) =>
        State.MapEventProgress.IsCompleted(mapId, locationId, eventId);

}

public sealed record MapEnterResult
{
    public required MapDefinition Map { get; init; }
    public required int ConsumedTimeSlots { get; init; }
    public IReadOnlyList<(string MapId, MapLocationDefinition Location, MapEventDefinition? Event)> Locations { get; init; } = [];
    public MapPosition? HeroPosition { get; init; }
}

public sealed class MapInteractionResult : IDisposable
{
    public ParsedCall? Command { get; init; }
    public int ConsumedTimeSlots { get; init; }
    public MapMovementResult? Movement { get; init; }
    public string? Message { get; init; }
    internal SessionExecution? Execution { get; init; }
    internal MapEventKey? MapEventCompletionKey { get; init; }

    public void Dispose() => Execution?.Dispose();
}

public sealed record MapMovementResult(
    string MapId,
    MapPosition From,
    MapPosition To);
