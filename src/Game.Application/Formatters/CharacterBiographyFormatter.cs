using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Application.Formatters;

public static class CharacterBiographyFormatter
{
    public static string FormatCn(CharacterInstance character, IContentRepository content, JournalState journal)
    {
        var definition = character.Definition;
        var introduction = definition.Biography;
        if (introduction is null && content.TryGetResource($"人物.{definition.Id}", out var resource))
            introduction = resource.Value.Trim();

        var history = journal.ForCharacter(character.Id)
            .Select(e => $"{ClockFormatter.FormatDateTimeCn(ClockState.Restore(e.Timestamp))}\n{e.Text}");
        var events = string.Join("\n\n", history);
        if (string.IsNullOrWhiteSpace(introduction)) introduction = "此人来历，尚待打听。";
        if (events.Length == 0) events = "尚无往事。";
        return $"【人物小传】\n{introduction}\n\n【江湖往事】\n{events}";
    }
}
