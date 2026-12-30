namespace Game.Application.Mods;

/// <summary>Check the complete batch without executing any plugin code.</summary>
public static class ModPluginPreflight
{
    public static void Validate(ModLoadout loadout, bool allowCodeAssemblies = true)
    {
        ArgumentNullException.ThrowIfNull(loadout);
        var claimed = new Dictionary<string, (string Id, bool Exclusive)>(StringComparer.Ordinal);
        foreach (var mod in loadout.ModsInLoadOrder)
        {
            var manifest = mod.Manifest;
            manifest.ValidateCodeDeclaration();
            if (!allowCodeAssemblies)
            {
                if (manifest.RequiresCode)
                    throw new InvalidOperationException($"Mod '{mod.ModId}' requires code but this platform disables plugins.");
                continue;
            }
            if (manifest.ApiVersion is int api && api != ModModuleApi.CurrentVersion)
                throw new InvalidOperationException($"Mod '{mod.ModId}' requires API {api}, host supports {ModModuleApi.CurrentVersion}.");
            foreach (var name in manifest.Capabilities ?? [])
            {
                var exclusive = manifest.ExclusiveCapabilities?.Contains(name) == true;
                if (claimed.TryGetValue(name, out var previous) && (previous.Exclusive || exclusive))
                    throw new InvalidOperationException($"Capability '{name}' conflicts between '{previous.Id}' and '{mod.ModId}'.");
                claimed[name] = (mod.ModId, exclusive);
            }
        }

        if (!allowCodeAssemblies) return;
        foreach (var mod in loadout.ModsInLoadOrder)
        {
            var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in mod.AssemblyFilePaths)
            {
                var (id, _) = ModAssemblyLoadContext.Inspect(mod, path);
                if (!identities.Add(id)) throw new FileLoadException($"Mod '{mod.ModId}' duplicates assembly '{id}'.");
            }
        }
    }
}
