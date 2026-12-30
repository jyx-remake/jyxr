using System.Diagnostics.CodeAnalysis;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Model;

namespace Game.Application.Mods;

public static class ModModuleApi
{
    public const int CurrentVersion = 3;
}

public sealed record ModModuleContext(
    ModContext Mod,
    IContentRepository ContentRepository,
    GameConfig Config,
    IDiagnosticLogger Logger);

public interface IModModule
{
    string ModuleId { get; }
    // A v1 binary may omit this member. Never let an old DLL silently adopt a newer ABI.
    int ApiVersion => 1;
    void RegisterBattleEffects(ModBattleEffectRegistration effects) { }
    void Register(ModRuntimeRegistry registry, ModModuleContext context);
}

public sealed class ModBattleEffectRegistration
{
    private readonly CustomBattleEffectRegistry _effects;
    private readonly string _prefix;

    internal ModBattleEffectRegistration(CustomBattleEffectRegistry effects, string modId) =>
        (_effects, _prefix) = (effects, modId + ".");

    private string Id(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _prefix + name;
    }

    public void Register<T, TContext>(string name, CustomBattleEffectHandler<T, TContext> handler)
        where TContext : class, IBattleEffectContext => _effects.Register(Id(name), handler);

    public void Register<T>(string name, CustomAbilityBattleEffectHandler<T> handler) =>
        _effects.Register(Id(name), handler);
}

public sealed record ModServiceRegistration(
    Type ServiceType,
    string OwnerModId,
    string ImplementationType);

public sealed class ModRuntimeRegistry
{
    public CustomBattleEffectRegistry BattleEffects { get; private set; } = CustomBattleEffectRegistry.Default.Fork();
    private readonly Dictionary<Type, Entry> _entries = [];
    private readonly List<IDisposable> _disposables = [];

    internal Dictionary<string, ModStateSchema> StateSchemas { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, string?> StateOwners { get; } = new(StringComparer.Ordinal);
    private readonly List<(string? Owner, Func<ModSessionContext, IDisposable> Bind)> _features = [];
    private readonly List<Func<ModStoryCommandContext, object>> _storyCommandFactories = [];
    private bool _closed;
    private bool _sealed;

    internal void Seal() => _sealed = true;

    private void RequireRegistration()
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        if (_sealed) throw new InvalidOperationException("Runtime registration has finished.");
    }

    internal string? RegisteringMod { get; set; }
    internal IReadOnlyList<Func<ModStoryCommandContext, object>> StoryCommandFactories => _storyCommandFactories;

    public void RegisterState(ModStateSchema schema)
    {
        RequireRegistration();
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(schema.Validate);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema.Id);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(schema.Version);
        if (RegisteringMod != null && !schema.Id.StartsWith(RegisteringMod + ".", StringComparison.Ordinal))
            throw new InvalidOperationException($"State '{schema.Id}' must be prefixed by '{RegisteringMod}.'.");
        if (schema.Id.IndexOf('.') <= 0 || schema.Id.EndsWith('.') || !StateSchemas.TryAdd(schema.Id, schema))
            throw new InvalidOperationException($"Invalid or duplicate MOD state ID '{schema.Id}'.");
        StateOwners.Add(schema.Id, RegisteringMod);
    }

    public void OnSessionCreated(Func<ModSessionContext, IDisposable> bind)
    {
        RequireRegistration();
        ArgumentNullException.ThrowIfNull(bind);
        _features.Add((RegisteringMod, bind));
    }

    public void RegisterStoryCommands(Func<ModStoryCommandContext, object> factory)
    {
        RequireRegistration();
        ArgumentNullException.ThrowIfNull(factory);
        _storyCommandFactories.Add(factory);
    }

    internal void BindFeatures(ModSessionContext context)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        var start = _disposables.Count;
        try
        {
            foreach (var (owner, bind) in _features)
            {
                var scoped = owner == null ? context : context with { States = context.States.ForOwner(owner) };
                _disposables.Add(bind(scoped) ?? throw new InvalidOperationException("Missing session subscription."));
            }
        }
        catch
        {
            DisposeFrom(start, null);
            throw;
        }
    }

    // Entries are immutable. A candidate may replace them without taking ownership of parent resources.
    internal ModRuntimeRegistry CreateChild()
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        var child = new ModRuntimeRegistry { BattleEffects = BattleEffects.Fork() };
        foreach (var pair in _entries) child._entries.Add(pair.Key, pair.Value);
        foreach (var pair in StateSchemas) child.StateSchemas.Add(pair.Key, pair.Value);
        foreach (var pair in StateOwners) child.StateOwners.Add(pair.Key, pair.Value);
        child._features.AddRange(_features);
        child._storyCommandFactories.AddRange(_storyCommandFactories);
        return child;
    }

    public static ModRuntimeRegistry CreateDefault()
    {
        var registry = new ModRuntimeRegistry();
        registry.Register(new BattleRuleSet());
        registry.Register<CraftRecipeRule>(static recipe => recipe);
        registry.Register(CharacterGrowthRules.Default);
        registry.Register(SkillGrowthRules.Default);
        registry.Register<ResourceGrowthRule>(ProgressionRules.ResourceLimit);
        registry.Register<RoundStartRule>(ProgressionRules.StartRound);
        registry.Register<BattleActionPolicy>(BattleActionScope.Allow);
        registry.Register<IBattleFormula>(new StandardBattleFormula());
        registry.Register<BattleRewardRule>(static (_, _, settlement) => settlement);
        registry.Register<IBattleAgentFactory>(new DefaultBattleAgentFactory());
        return registry;
    }

    public GameConfig ResolveConfig(GameConfig config) => config.WithGrowth(new(
        TryGet<CharacterGrowthRules>(out var characters) ? characters : config.Growth.Character,
        TryGet<SkillGrowthRules>(out var skills) ? skills : config.Growth.Skill));

    public void Register<TService>(TService implementation, string ownerModId = "engine")
        where TService : class
    {
        RequireRegistration();
        ArgumentNullException.ThrowIfNull(implementation);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerModId);
        var owner = ResolveOwner(ownerModId);
        if (!_entries.TryAdd(typeof(TService), new Entry(implementation, owner, RegisteringMod == null && owner == "engine")))
            throw Conflict<TService>(owner);
    }

    // Replacing an already decorated service would silently drop earlier modules.
    public void Replace<TService>(TService implementation, string ownerModId) where TService : class
    {
        RequireRegistration();
        ArgumentNullException.ThrowIfNull(implementation);
        var owner = ResolveOwner(ownerModId);
        _ = GetRequired<TService>();
        if (!_entries[typeof(TService)].Replaceable) throw Conflict<TService>(owner);
        _entries[typeof(TService)] = new Entry(implementation, owner);
    }

    private InvalidOperationException Conflict<T>(string owner) =>
        new($"Service '{typeof(T).FullName}' already provided by '{_entries[typeof(T)].OwnerModId}', conflict with '{owner}'.");

    private string ResolveOwner(string owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        if (RegisteringMod == null) return owner;
        if (owner != "engine" && owner != RegisteringMod)
            throw new InvalidOperationException($"Module '{RegisteringMod}' cannot register for '{owner}'.");
        return RegisteringMod;
    }

    public void Decorate<TService>(Func<TService, TService> decorator, string ownerModId)
        where TService : class
    {
        RequireRegistration();
        ArgumentNullException.ThrowIfNull(decorator);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerModId);
        var owner = ResolveOwner(ownerModId);
        var current = GetRequired<TService>();
        var prior = _entries[typeof(TService)];
        var next = decorator(current)
            ?? throw new InvalidOperationException(
                $"Decorator for service '{typeof(TService).FullName}' from mod '{ownerModId}' returned null.");
        if (!ReferenceEquals(prior, _entries[typeof(TService)])) throw Conflict<TService>(owner);
        _entries[typeof(TService)] = new Entry(next, owner);
    }

    public bool TryGet<TService>([NotNullWhen(true)] out TService? service)
        where TService : class
    {
        if (_entries.TryGetValue(typeof(TService), out var entry) && entry.Instance is TService typed)
        {
            service = typed;
            return true;
        }

        service = null;
        return false;
    }

    public TService GetRequired<TService>()
        where TService : class
    {
        if (TryGet<TService>(out var service))
        {
            return service;
        }

        throw new InvalidOperationException($"Required runtime service '{typeof(TService).FullName}' is not registered.");
    }

    public IReadOnlyList<ModServiceRegistration> GetRegistrations() =>
        _entries
            .OrderBy(static pair => pair.Key.FullName, StringComparer.Ordinal)
            .Select(static pair => new ModServiceRegistration(
                pair.Key,
                pair.Value.OwnerModId,
                pair.Value.Instance.GetType().FullName ?? pair.Value.Instance.GetType().Name))
            .ToArray();

    public void RegisterDisposable(IDisposable disposable)
    {
        RequireRegistration();
        ArgumentNullException.ThrowIfNull(disposable);
        _disposables.Add(disposable);
    }

    internal void DisposeOwnedResources(IDiagnosticLogger? logger = null)
    {
        if (_closed) return;
        _closed = true;
        DisposeFrom(0, logger);
        _entries.Clear();
        StateSchemas.Clear();
        StateOwners.Clear();
        _features.Clear();
        _storyCommandFactories.Clear();
        BattleEffects = CustomBattleEffectRegistry.Default;
    }

    private void DisposeFrom(int start, IDiagnosticLogger? logger)
    {
        for (var i = _disposables.Count - 1; i >= start; i--)
        {
            try { _disposables[i].Dispose(); }
            catch (Exception error) { logger?.Warning($"Failed to dispose mod runtime resource: {error.Message}"); }
        }
        _disposables.RemoveRange(start, _disposables.Count - start);
    }

    private sealed record Entry(object Instance, string OwnerModId, bool Replaceable = false);
}
