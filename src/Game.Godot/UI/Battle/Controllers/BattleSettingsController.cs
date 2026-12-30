using Game.Presentation.Battle;
using Godot;

namespace Game.Godot.UI.Battle;

internal sealed class BattleSettingsController(
    BattleBoardView board,
    CanvasItem speedUpActive,
    CanvasItem autoBattleActive,
    BaseButton continuousButton,
    Func<BattleAutomation> getAutomation,
    Func<bool> isInsideTree,
    Action<string> appendLog)
{
    private const int MinSpeedMultiplier = 1;
    private const int MaxSpeedMultiplier = 5;
    private readonly double _initialTimeScale = Engine.TimeScale;
    private bool _speedUpEnabled;
    private int _speedMultiplier = 2;

    public void Load()
    {
        var settings = Game.UserSettings.Current;
        _speedUpEnabled = settings.BattleSpeedUp;
        _speedMultiplier = Math.Clamp(settings.BattleSpeedMultiplier, MinSpeedMultiplier, MaxSpeedMultiplier);
        board.ShowBaseBoard = settings.ShowBattleBoard;
        ApplyTimeScale();
        RefreshButtons();
    }

    public void ToggleSpeedUp()
    {
        _speedUpEnabled = !_speedUpEnabled;
        ApplyTimeScale();
        RefreshButtons();
        appendLog(_speedUpEnabled ? "已开启战斗加速。" : "已关闭战斗加速。");
    }

    public void RefreshButtons()
    {
        if (!isInsideTree()) return;
        speedUpActive.Visible = _speedUpEnabled;
        var automation = getAutomation();
        autoBattleActive.Visible = automation.IsAutomated;
        continuousButton.SelfModulate = automation.Continuous ? Colors.Red : Colors.White;
        continuousButton.TooltipText = automation.Continuous
            ? (automation.AutoBattle ? "恢复普通自动战斗（R）" : "恢复手动战斗（R）")
            : "连播：多人同时交锋，奥义在战场内直接出招（R）";
    }

    public void RestoreTimeScale() => Engine.TimeScale = _initialTimeScale;

    public void Save()
    {
        Game.UserSettings.Update(settings => settings with
        {
            AutoBattle = getAutomation().AutoBattle,
            BattleSpeedUp = _speedUpEnabled,
            BattleSpeedMultiplier = _speedMultiplier,
        });
    }

    private void ApplyTimeScale() =>
        Engine.TimeScale = _speedUpEnabled ? _initialTimeScale * _speedMultiplier : _initialTimeScale;
}
