namespace Game.Application;

public sealed record ModDiagnosticEvent(string Text) : IModSessionEvent;

internal sealed class ModExtensionLibrary(GameSession session)
{
    private ModExtensionService Service => session.Extensions;

    [ExpressionFunction("field_number")]
    public double Number(string id, string target) => Service.Read(id, target).AsNumber(id);
    [ExpressionFunction("field_bool")]
    public bool Boolean(string id, string target) => Service.Read(id, target).AsBoolean(id);
    [ExpressionFunction("field_text")]
    public string Text(string id, string target) => Service.Read(id, target).AsString(id);

    [ExpressionFunction("rule_bool")]
    public bool RuleBool(string id, params ExpressionValue[] args) => Service.EvaluateRule(id, args).AsBoolean(id);
    [ExpressionFunction("rule_number")]
    public double RuleNumber(string id, params ExpressionValue[] args) => Service.EvaluateRule(id, args).AsNumber(id);
    [ExpressionFunction("rule_text")]
    public string RuleText(string id, params ExpressionValue[] args) => Service.EvaluateRule(id, args).AsString(id);

    [StoryCommand("field_add")]
    public void Add(string id, string target, double delta) => Service.Add(id, target, delta);
    [StoryCommand("field_reset")]
    public void Reset(string id, string target) => Service.ResetField(id, target);
    [StoryCommand("run_action")]
    public void Run(string id, params ExpressionValue[] args) => Service.Run(id, args);
    [StoryCommand("emit_signal")]
    public void Emit(string id, string subject, double amount) => Service.Emit(id, subject, amount);

    [DebugCommand("mod_explain")]
    public void Explain(string expression) => Report(Service.Explain(expression));

    [DebugCommand("mod_history")]
    public void History(string id = "")
    {
        var lines = Service.History.Where(x => id.Length == 0 || x.Key.Id == id).TakeLast(10)
            .Select(x => $"{x.Key.Id}[{x.Key.TargetId}] {x.Before} → {x.After} · {x.Source}");
        Report(string.Join("\n", lines.DefaultIfEmpty("本次读取进度后暂无变更")));
    }

    private void Report(string text)
    {
        session.DiagnosticLogger.Info(text);
        session.Events.Publish(new ModDiagnosticEvent(text));
    }
}
