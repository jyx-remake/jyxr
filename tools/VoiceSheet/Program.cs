using System.Text.Json;
using System.Text.RegularExpressions;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Core.Serialization;
using Game.Core.Story;

if (args.Length == 0)
{
    Console.Error.WriteLine("Usage: VoiceSheet <base-mod-directory> [addon-directory ...] > lines.jsonl");
    return 1;
}

var project = ProjectDataRoot.FromPath(Directory.GetCurrentDirectory());
var mods = args.Select(path => ModRegistry.LoadMod(project, path)).ToArray();
var loadout = new ModLoadoutResolver(mods).Resolve(mods[0].ModId, mods.Skip(1).Select(m => m.ModId).ToArray());
var inputs = loadout.ModsInLoadOrder.Select(m => new ModContentInput(m.ModId, m.ModDirectoryPath,
    m == loadout.PrimaryMod, loadout.GetContentDependencies(m))).ToArray();
var content = new JsonContentLoader().LoadModContent(inputs);
var voices = content.Config.Voices;
var lines = new Dictionary<string, (string Speaker, string Text, List<string> Segments, List<int> Positions)>(StringComparer.Ordinal);
var total = 0;
foreach (var entry in content.Repository.StorySegments.Values)
{
    var position = 0;
    foreach (var (speaker, text, explicitId) in Visit(entry.Segment.Steps))
    {
        if (string.IsNullOrWhiteSpace(text)) continue;
        var id = explicitId ?? VoiceCatalog.LineId(speaker, text);
        if (!lines.TryGetValue(id, out var row)) lines[id] = row = (speaker, text, [], []);
        if (row.Speaker != speaker || row.Text != text)
            throw new InvalidDataException($"Conflicting voice ID '{id}' in '{row.Segments[0]}' and '{entry.Id}'.");
        row.Segments.Add(entry.Id);
        row.Positions.Add(++position);
        total++;
    }
}

foreach (var (id, (speaker, text, segments, positions)) in lines.OrderBy(pair => pair.Key, StringComparer.Ordinal))
{
    var spoken = Regex.Replace(text.Replace("[br]", " "), @"\[/?[A-Za-z_]+(?:=[^\]]*)?\]", "");
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        id, speaker, profile = voices.Speakers.GetValueOrDefault(speaker, speaker),
        text, spoken, review = Regex.IsMatch(spoken + speaker, @"\$[A-Z_][A-Z0-9_]*\$"),
        segments, positions, audio = voices.Dialogue.GetValueOrDefault(id)
    }, GameJson.Default));
}
Console.Error.WriteLine($"{total} prompts and lines, {lines.Count} unique voice IDs.");
return 0;

static IEnumerable<(string, string, string?)> Visit(IEnumerable<Step> steps)
{
    foreach (var step in steps)
    {
        if (step is DialogueStep line) yield return (line.Speaker, line.Text, line.VoiceId);
        if (step is ChoiceStep choice)
            yield return (choice.Prompt.Speaker, choice.Prompt.Text, choice.Prompt.VoiceId);

        IEnumerable<Step> nested = step switch
        {
            ChoiceStep menu => menu.Blocks.SelectMany(Options).SelectMany(o => o.Steps),
            BattleStep battle => battle.Outcomes.Values.SelectMany(s => s),
            BranchStep branch => branch.Cases.SelectMany(c => c.Steps).Concat(branch.Fallback ?? []),
            _ => []
        };
        foreach (var child in Visit(nested)) yield return child;
    }
}

static IEnumerable<ChoiceOption> Options(ChoiceBlock block) => block switch
{
    ChoiceOptionsBlock list => list.Options,
    ChoiceBranchBlock branch => branch.Cases.SelectMany(c => c.Options).Concat(branch.Fallback ?? []),
    _ => throw new InvalidDataException($"Unknown choice block {block.GetType().Name}")
};
