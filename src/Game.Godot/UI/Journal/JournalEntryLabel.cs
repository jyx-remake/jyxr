using Game.Application;
using Game.Core.Model;
using Godot;

namespace Game.Godot.UI;

public partial class JournalEntryLabel : Label
{
    public void Setup(JournalEntry entry, string? title)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var subject = title is null ? "" : $"　《{title}》";
        Text = $"{ClockFormatter.FormatLogPrefixCn(ClockState.Restore(entry.Timestamp))}{subject}\n{entry.Text}";
    }
}
