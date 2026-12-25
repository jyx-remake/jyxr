using System.Security.Cryptography;
using System.Text;

namespace Game.Core.Model;

public sealed record BattleVoiceSettings
{
    public double AttackChance { get; init; } = 0.25;
    public double HurtChance { get; init; } = 0.35;
    public int GlobalCooldownMs { get; init; } = 1200;
    public int ActorCooldownMs { get; init; } = 3000;
    public int SkillCooldownMs { get; init; } = 8000;
}

/// <summary>Content references only. No streams or playback state are retained here.</summary>
public sealed class VoiceCatalog
{
    public Dictionary<string, string> Dialogue { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Speakers { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, Dictionary<string, string[]>> Profiles { get; init; } = new(StringComparer.Ordinal);

    public static string LineId(string speaker, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(speaker + "\0" + text);
        return "dlg_" + Convert.ToHexStringLower(SHA256.HashData(bytes).AsSpan(0, 16));
    }

    public IEnumerable<string[]> Clips(string actor, CharacterGender gender, string cue)
    {
        var profile = Speakers.GetValueOrDefault(actor, actor);
        if (Profiles.TryGetValue(profile, out var personal) && personal.TryGetValue(cue, out var clips))
            yield return clips;

        var shared = gender switch
        {
            CharacterGender.Male => "@male",
            CharacterGender.Female => "@female",
            _ => null
        };
        if (shared != null && shared != profile &&
            Profiles.TryGetValue(shared, out var common) && common.TryGetValue(cue, out var defaults))
            yield return defaults;
    }
}
