using System.Reflection;
using Game.Core.Abstractions;
using Game.Core.Model;

namespace Game.Application.Mods;

public sealed record LoadedModModuleInfo(
    string ModId,
    string AssemblyPath,
    string ModuleId,
    string TypeName);

public sealed class ModRuntimeHost : IDisposable
{
    private readonly List<ModAssemblyLoadContext> _loadContexts;
    private readonly IDiagnosticLogger _logger;
    private bool _disposed;

    private ModRuntimeHost(
        ModRuntimeRegistry services,
        IReadOnlyList<LoadedModModuleInfo> loadedModules,
        List<ModAssemblyLoadContext> loadContexts,
        IDiagnosticLogger logger)
    {
        Services = services;
        LoadedModules = loadedModules;
        _loadContexts = loadContexts;
        _logger = logger;
    }

    public ModRuntimeRegistry Services { get; }
    public IReadOnlyList<LoadedModModuleInfo> LoadedModules { get; }

    public static ModRuntimeHost Load(
        ModLoadout loadout,
        IContentRepository contentRepository,
        GameConfig config,
        ModRuntimeRegistry? registry = null,
        IDiagnosticLogger? logger = null,
        bool allowCodeAssemblies = true)
    {
        ArgumentNullException.ThrowIfNull(loadout);
        ArgumentNullException.ThrowIfNull(contentRepository);
        ArgumentNullException.ThrowIfNull(config);
        return LoadWithContent(loadout, _ => (contentRepository, config), registry, logger, allowCodeAssemblies);
    }

    public static ModRuntimeHost LoadWithContent(
        ModLoadout loadout,
        Func<Core.Battle.CustomBattleEffectRegistry, (IContentRepository Repository, GameConfig Config)> loadContent,
        ModRuntimeRegistry? registry = null,
        IDiagnosticLogger? logger = null,
        bool allowCodeAssemblies = true)
    {
        ArgumentNullException.ThrowIfNull(loadout);
        ArgumentNullException.ThrowIfNull(loadContent);
        var pending = new List<Action<IContentRepository, GameConfig>>();

        ModPluginPreflight.Validate(loadout, allowCodeAssemblies);
        var targetRegistry = registry?.CreateChild() ?? ModRuntimeRegistry.CreateDefault();
        var effectiveLogger = logger ?? NullDiagnosticLogger.Instance;
        var loadContexts = new List<ModAssemblyLoadContext>();
        var loadedModuleIds = new HashSet<string>(StringComparer.Ordinal);
        var loadedModules = new List<LoadedModModuleInfo>();

        try
        {
            foreach (var mod in loadout.ModsInLoadOrder)
            {
                if (mod.AssemblyFilePaths.Count == 0)
                {
                    continue;
                }

                if (!allowCodeAssemblies)
                {
                    effectiveLogger.Warning(
                        $"Mod '{mod.ModId}' declares {mod.AssemblyFilePaths.Count} code assembly file(s), " +
                        "but dynamic code loading is disabled on this platform. Falling back to built-in services.");
                    continue;
                }

                var countBefore = loadedModules.Count;
                var paths = mod.AssemblyFilePaths;
                var loadContext = new ModAssemblyLoadContext(mod, paths);
                loadContexts.Add(loadContext);
                foreach (var assemblyPath in paths)
                {
                    var assembly = loadContext.LoadEntry(assemblyPath);
                    RegisterModulesFromAssembly(
                        assembly,
                        mod,
                        pending,
                        targetRegistry,
                        effectiveLogger,
                        loadedModuleIds,
                        loadedModules,
                        assemblyPath);
                }
                if (mod.Manifest.RequiresCode && loadedModules.Count == countBefore)
                    throw new InvalidOperationException($"Mod '{mod.ModId}' requires code but contains no public IModModule.");
            }

            targetRegistry.BattleEffects.Seal();
            var content = loadContent(targetRegistry.BattleEffects);
            foreach (var bind in pending) bind(content.Repository, content.Config);
            targetRegistry.Seal();
            return new ModRuntimeHost(targetRegistry, loadedModules, loadContexts, effectiveLogger);
        }
        catch
        {
            targetRegistry.DisposeOwnedResources(effectiveLogger);
            foreach (var context in loadContexts)
            {
                context.Unload();
            }

            throw;
        }
    }

    internal static void RegisterModulesFromAssembly(
        Assembly assembly,
        ModContext mod,
        List<Action<IContentRepository, GameConfig>> pending,
        ModRuntimeRegistry registry,
        IDiagnosticLogger logger,
        ISet<string> loadedModuleIds,
        ICollection<LoadedModModuleInfo> loadedModules,
        string assemblyPath)
    {
        Type[] exported;
        try { exported = assembly.GetExportedTypes(); }
        catch (Exception error)
        {
            throw new InvalidOperationException($"Mod '{mod.ModId}' discovery failed in '{assemblyPath}': {error.Message}", error);
        }
        var moduleTypes = exported
            .Where(static type => !type.IsAbstract && !type.IsInterface && typeof(IModModule).IsAssignableFrom(type))
            .OrderBy(static type => type.FullName, StringComparer.Ordinal)
            .ToArray();

        if (moduleTypes.Length == 0)
        {
            logger.Warning($"Mod '{mod.ModId}' assembly '{assemblyPath}' contains no exported IModModule implementations.");
            return;
        }

        foreach (var moduleType in moduleTypes)
        {
            if (moduleType.GetConstructor(Type.EmptyTypes) is null)
            {
                throw new InvalidOperationException(
                    $"Mod '{mod.ModId}' module type '{moduleType.FullName}' must define a public parameterless constructor.");
            }

            IModModule? module;
            try { module = Activator.CreateInstance(moduleType) as IModModule; }
            catch (Exception error)
            {
                throw new InvalidOperationException($"Mod '{mod.ModId}' constructor '{moduleType}' in '{assemblyPath}' failed: {error.GetBaseException().Message}", error);
            }
            if (module is null)
            {
                throw new InvalidOperationException(
                    $"Mod '{mod.ModId}' module type '{moduleType.FullName}' could not be instantiated as IModModule.");
            }

            if (module.ApiVersion != ModModuleApi.CurrentVersion)
            {
                throw new InvalidOperationException(
                    $"Mod '{mod.ModId}' module '{moduleType.FullName}' targets API version {module.ApiVersion}, " +
                    $"but this client supports API version {ModModuleApi.CurrentVersion}.");
            }

            if (string.IsNullOrWhiteSpace(module.ModuleId))
            {
                throw new InvalidOperationException(
                    $"Mod '{mod.ModId}' module type '{moduleType.FullName}' returned an empty ModuleId.");
            }

            if (!loadedModuleIds.Add(module.ModuleId))
            {
                throw new InvalidOperationException(
                    $"Duplicate mod module id '{module.ModuleId}' declared by mod '{mod.ModId}' in '{moduleType.FullName}'.");
            }

            module.RegisterBattleEffects(new(registry.BattleEffects, mod.ModId));
            pending.Add((repository, config) =>
            {
                registry.RegisteringMod = mod.ModId;
                try { module.Register(registry, new(mod, repository, config, logger)); }
                catch (Exception error)
                {
                    throw new InvalidOperationException(
                        $"Mod '{mod.ModId}' Register '{module.ModuleId}' in '{assemblyPath}' failed: {error.Message}", error);
                }
                finally { registry.RegisteringMod = null; }
                logger.Info($"Loaded mod module '{module.ModuleId}' from mod '{mod.ModId}' ({moduleType.FullName}).");
            });
            loadedModules.Add(new LoadedModModuleInfo(
                mod.ModId,
                assemblyPath,
                module.ModuleId,
                moduleType.FullName ?? moduleType.Name));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Services.DisposeOwnedResources(_logger);
        foreach (var context in _loadContexts)
        {
            context.Unload();
        }

        _loadContexts.Clear();
    }

}
