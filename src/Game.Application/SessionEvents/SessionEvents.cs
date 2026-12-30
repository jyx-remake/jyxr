namespace Game.Application;

public sealed class SessionEvents
{
    private readonly object _syncRoot = new();
    private readonly Dictionary<Type, List<HandlerRegistration>> _handlersByType = [];
    private readonly List<Action<ISessionEvent>> _allHandlers = [];

    public IDisposable Subscribe<TEvent>(Action<TEvent> handler)
        where TEvent : class, ISessionEvent
    {
        ArgumentNullException.ThrowIfNull(handler);

        var registration = new HandlerRegistration(handler, sessionEvent => handler((TEvent)sessionEvent));
        lock (_syncRoot)
        {
            var eventType = typeof(TEvent);
            if (!_handlersByType.TryGetValue(eventType, out var handlers))
            {
                handlers = [];
                _handlersByType.Add(eventType, handlers);
            }

            handlers.Add(registration);
        }

        return new Subscription(() => Unsubscribe<TEvent>(registration));
    }

    public IDisposable SubscribeAll(Action<ISessionEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        lock (_syncRoot)
        {
            _allHandlers.Add(handler);
        }

        return new Subscription(() => UnsubscribeAll(handler));
    }

    public void Publish<TEvent>(TEvent sessionEvent)
        where TEvent : class, ISessionEvent
    {
        ArgumentNullException.ThrowIfNull(sessionEvent);

        Action<ISessionEvent>[] typedHandlers;
        Action<ISessionEvent>[] allHandlers;
        lock (_syncRoot)
        {
            typedHandlers = _handlersByType.TryGetValue(sessionEvent.GetType(), out var handlers)
                ? handlers.Select(static handler => handler.Invoke).ToArray()
                : [];
            allHandlers = _allHandlers.ToArray();
        }

        foreach (var handler in typedHandlers)
        {
            handler(sessionEvent);
        }

        foreach (var handler in allHandlers)
        {
            handler(sessionEvent);
        }
    }

    private void Unsubscribe<TEvent>(HandlerRegistration registration)
        where TEvent : class, ISessionEvent
    {
        lock (_syncRoot)
        {
            var eventType = typeof(TEvent);
            if (!_handlersByType.TryGetValue(eventType, out var handlers))
            {
                return;
            }

            handlers.Remove(registration);
            if (handlers.Count == 0)
            {
                _handlersByType.Remove(eventType);
            }
        }
    }

    private void UnsubscribeAll(Action<ISessionEvent> handler)
    {
        lock (_syncRoot)
        {
            _allHandlers.Remove(handler);
        }
    }

    private sealed record HandlerRegistration(Delegate Original, Action<ISessionEvent> Invoke);

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        private Action? _unsubscribe = unsubscribe;

        public void Dispose()
        {
            Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
        }
    }
}

public interface ISessionEvent;

// Only payloads safe to share with plugins opt in. Checkpoints contain live engine state.
public interface IModSessionEvent : ISessionEvent;

public sealed record MapChangedEvent(string MapId) : IModSessionEvent;

public sealed record MapReturnedEvent(string MapId) : IModSessionEvent;

public sealed record ClockChangedEvent : IModSessionEvent;

public sealed record CurrencyChangedEvent : IModSessionEvent;

public sealed record AdventureStateChangedEvent : IModSessionEvent;

public sealed record InventoryChangedEvent : IModSessionEvent;

public sealed record ChestChangedEvent : IModSessionEvent;

public sealed record ItemAcquiredEvent(
    string ItemId,
    string ItemName,
    int Quantity) : IModSessionEvent;

public enum ToastTone
{
    Normal,
    Important,
    Error,
}

public sealed record ToastRequestedEvent(string Message, ToastTone Tone = ToastTone.Normal, string? SoundEffectId = null) : IModSessionEvent;

public sealed record AutoSaveRequestedEvent(
    string Reason,
    Game.Core.Model.GameState State,
    Game.Core.Persistence.SaveGame Save) : ISessionEvent
{
    public bool IsEntrance { get; init; }
}

public sealed record PartyChangedEvent : IModSessionEvent;

public sealed record CharacterChangedEvent(string CharacterId) : IModSessionEvent;

public sealed record CharacterLeveledUpEvent(string CharacterId, int OldLevel, int NewLevel) : IModSessionEvent;

public sealed record JournalChangedEvent : IModSessionEvent;

public sealed record StoryStateChangedEvent : IModSessionEvent;

public sealed record QuestBookChangedEvent : IModSessionEvent;

public sealed record SaveLoadedEvent : IModSessionEvent;

public sealed record ExecutionAbortedEvent : IModSessionEvent;

public sealed record ProfileChangedEvent : IModSessionEvent;

public sealed record ProfileLoadedEvent : IModSessionEvent;

public sealed record AchievementUnlockedEvent(string AchievementId) : IModSessionEvent;
