using System.Text.Json;
using Game.Core.Model;
using Game.Core.Persistence;

namespace Game.Application.Mods;

/// <summary>Migration returns a complete document in the current version. Throw to reject the candidate.</summary>
public sealed record ModStateSchema(
    string Id, int Version, Action<JsonElement> Validate,
    Func<int, JsonElement, JsonElement>? Migrate = null);

public sealed record ModSessionContext(
    ModEventSubscriptions Events, ModExtensionService Extensions, ModStateService States);

public sealed class ModEventSubscriptions
{
    private readonly SessionEvents _events;
    internal ModEventSubscriptions(SessionEvents events) => _events = events;
    public IDisposable Subscribe<TEvent>(Action<TEvent> handler) where TEvent : class, IModSessionEvent =>
        _events.Subscribe(handler);

    public IDisposable SubscribeAll(Action<IModSessionEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return _events.SubscribeAll(e => { if (e is IModSessionEvent visible) handler(visible); });
    }
}

public sealed class ModStateService
{
    private readonly GameSession _session;
    private IReadOnlyDictionary<string, ModStateSchema> Schemas => _session.RuntimeServices.StateSchemas;
    private readonly string? _owner;
    internal ModStateService(GameSession session, string? owner = null) => (_session, _owner) = (session, owner);
    internal ModStateService ForOwner(string owner) => new(_session, owner);

    private void RequireAccess(string id)
    {
        if (_owner != null && _session.RuntimeServices.StateOwners.GetValueOrDefault(id) != _owner)
            throw new InvalidOperationException($"MOD '{_owner}' cannot access state '{id}'.");
    }

    public JsonElement? Read(string id)
    {
        RequireAccess(id);
        if (!Schemas.ContainsKey(id)) throw new InvalidOperationException($"Unknown MOD state '{id}'.");
        return _session.State.Story.ModStates.GetValueOrDefault(id)?.Data;
    }

    public void Write(string id, JsonElement data)
    {
        RequireAccess(id);
        if (!Schemas.TryGetValue(id, out var schema)) throw new InvalidOperationException($"Unknown MOD state '{id}'.");
        var state = _session.State;
        var next = Validate(schema, data);
        if (!ReferenceEquals(state, _session.State)) throw new InvalidOperationException("The session state changed.");
        state.Story.ModStates[id] = next;
    }

    private static ModStateRecord Validate(ModStateSchema schema, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Undefined)
            throw new InvalidOperationException($"Missing payload for '{schema.Id}'.");
        var owned = data.Clone();
        schema.Validate(owned);
        return new(schema.Id, schema.Version, owned);
    }

    internal void Prepare(StoryState candidate)
    {
        var changes = new List<ModStateRecord>();
        foreach (var entry in candidate.ModStates.Values)
        {
            if (!Schemas.TryGetValue(entry.Id, out var schema)) continue;
            if (entry.Version == schema.Version) { schema.Validate(entry.Data); continue; }
            if (entry.Version > schema.Version || schema.Migrate == null)
                throw new InvalidOperationException($"Cannot migrate '{entry.Id}' from v{entry.Version} to v{schema.Version}.");
            changes.Add(Validate(schema, schema.Migrate(entry.Version, entry.Data)));
        }
        foreach (var change in changes) candidate.ModStates[change.Id] = change;
    }
}
