using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application;

public sealed record FieldEdit(string Id, string TargetId, ExpressionValue? Value);
public sealed record FieldChange(FieldKey Key, ExpressionValue Before, ExpressionValue After, string Source);
public sealed record ModFieldsChangedEvent(IReadOnlyList<FieldChange> Changes) : IModSessionEvent;

public sealed partial class ModExtensionService
{
    private readonly GameSession _session;
    private readonly ModExtensions _definitions;
    private readonly ExpressionEnvironment _scope;
    private readonly ExpressionEvaluator _evaluator = new();
    private readonly Dictionary<FieldKey, FieldChange> _pending = [];
    private readonly Queue<FieldChange> _history = new();
    private Dictionary<FieldKey, (ExpressionValue? Value, string Source)>? _writes;
    private List<string>? _explanation;
    private int _steps;
    private int _depth;
    private const int MaxOperations = 4096;
    private const int MaxDepth = 64;

    internal ModExtensionService(GameSession session)
    {
        _session = session;
        _definitions = session.ContentRepository.Extensions;
        _scope = new GameExpressionEnvironment(session).Create();
        ValidateExpressions();
        if (_definitions.Subscriptions.Count > 0)
            session.Events.Subscribe<ItemAcquiredEvent>(e => Notify("item_acquired", e.ItemId, e.Quantity, ""));
    }

    public IReadOnlyList<FieldChange> History => _history.ToArray();

    public void BattleEnded(string battleId, bool won) =>
        Notify("battle_ended", battleId, won ? 1 : 0, won ? "win" : "lose");

    internal void Reset()
    {
        _pending.Clear();
        _history.Clear();
    }

    private FieldDefinition Field(string id, string target)
    {
        if (!_definitions.Fields.TryGetValue(id, out var field))
            throw new InvalidOperationException($"Unknown field '{id}'.");
        if (!field.Accepts(_session.ContentRepository, target))
            throw new InvalidOperationException($"Invalid {field.Target} target '{target}' for '{id}'.");
        return field;
    }

    public ExpressionValue Read(string id, string target)
    {
        var field = Field(id, target);
        var value = _writes != null && _writes.TryGetValue(new(id, target), out var draft)
            ? draft.Value ?? field.Initial : _session.State.Story.Fields.Read(field, target);
        _explanation?.Add($"{id}[{target}] = {value}");
        return value;
    }

    private void Stage(string id, string target, ExpressionValue? value, string source)
    {
        var field = Field(id, target);
        _writes![new(id, target)] = (value == null ? null : field.Normalize(value.Value, true), source);
    }

    // No external effects or awaits in the draft. A failed nested action discards every pending write.
    private void Atomic(Action body)
    {
        if (_writes != null) throw new InvalidOperationException("Reentrant MOD operation.");
        var draft = _writes = [];
        _steps = 0;
        try { body(); }
        finally { _writes = null; }
        var fields = _session.State.Story.Fields;
        foreach (var (key, entry) in draft)
        {
            var field = _definitions.Fields[key.Id];
            var before = _pending.TryGetValue(key, out var previous) ? previous.Before : fields.Read(field, key.TargetId);
            fields.Set(field, key.TargetId, entry.Value);
            var after = entry.Value ?? field.Initial;
            if (before == after) _pending.Remove(key);
            else _pending[key] = new(key, before, after, entry.Source);
        }
        Publish();
    }

    internal void Publish()
    {
        if (_pending.Count == 0 || !_session.Execution.CanSave) return;
        var changes = _pending.Values.ToArray();
        _pending.Clear();
        foreach (var change in changes)
        {
            if (_history.Count == 100) _history.Dequeue();
            _history.Enqueue(change);
        }
        _session.WorldTriggerService.RequestCheck();
        _session.Events.Publish(new ModFieldsChangedEvent(changes));
    }

    public void Apply(params FieldEdit[] edits) => Atomic(() =>
    {
        ArgumentNullException.ThrowIfNull(edits);
        foreach (var edit in edits) Stage(edit.Id, edit.TargetId, edit.Value, "field_batch");
    });

    public void Set(string id, string target, ExpressionValue value) => Atomic(() => Stage(id, target, value, "field_set"));
    public void Add(string id, string target, double delta) => Atomic(() =>
        Stage(id, target, ExpressionValue.FromNumber(Read(id, target).AsNumber(id) + delta), "field_add"));
    public void ResetField(string id, string target) => Atomic(() => Stage(id, target, null, "field_reset"));

    private sealed class Locals(IReadOnlyDictionary<string, ExpressionValue> args, IExpressionVariableResolver outer)
        : IExpressionVariableResolver
    {
        public bool TryResolve(string name, out ExpressionValue value) =>
            args.TryGetValue(name, out value) || outer.TryResolve(name, out value);
    }

    private ExpressionEnvironment Scope(IReadOnlyDictionary<string, ExpressionValue> locals)
    {
        return _scope with { Variables = new Locals(locals, _scope.Variables) };
    }

    private ExpressionEnvironment Bind(string id, IReadOnlyList<ModParameter> parameters, IReadOnlyList<ExpressionValue> args)
    {
        if (parameters.Count != args.Count) throw new InvalidOperationException($"{id} requires {parameters.Count} arguments.");
        var locals = new Dictionary<string, ExpressionValue>();
        for (int i = 0; i < args.Count; i++)
        {
            var p = parameters[i];
            if (p.Type.Kind() != args[i].Kind) throw new InvalidOperationException($"{id}.{p.Name} requires {p.Type}.");
            locals.Add(p.Name, args[i]);
        }
        return Scope(locals);
    }

    private void Enter(string id)
    {
        if (_depth == 0 && _writes == null) _steps = 0;
        if (_depth >= MaxDepth || ++_steps > MaxOperations)
            throw new InvalidOperationException($"MOD call budget exceeded at '{id}'.");
        _depth++;
    }

    public ExpressionValue EvaluateRule(string id, params ExpressionValue[] args)
    {
        if (!_definitions.Rules.TryGetValue(id, out var rule)) throw new InvalidOperationException($"Unknown rule '{id}'.");
        Enter(id);
        try
        {
            var result = Evaluate(rule.Value, Bind(id, rule.Parameters, args));
            if (result.Kind != rule.Type.Kind()) throw new InvalidOperationException($"{id} must return {rule.Type}.");
            _explanation?.Add($"{id} ({rule.Value.Source}) = {result}");
            return result;
        }
        finally { _depth--; }
    }

    public string Explain(string expression)
    {
        var parsed = new ExpressionParser().ParseExpression(expression, "mod_explain");
        if (parsed.Root.Calls().Any(c => c.Name == "chance"))
            throw new InvalidOperationException("条件解释不会重新抽取随机数。");
        var trace = _explanation = [];
        try
        {
            var result = Evaluate(parsed, _scope);
            trace.Add($"{expression} = {result}");
            return string.Join("\n", trace);
        }
        finally { _explanation = null; }
    }

    private ExpressionValue Evaluate(ParsedExpression expression, ExpressionEnvironment env)
    {
        if (_explanation is not { } lines) return _evaluator.Evaluate(expression, env);
        void Record(ExpressionSyntax node, ExpressionValue result)
        {
            if (ReferenceEquals(node, expression.Root) || node is LiteralExpressionSyntax) return;
            if (node is IdentifierExpressionSyntax variable)
            {
                lines.Add($"{variable.Name} = {result}");
                return;
            }
            if (node is CallExpressionSyntax call && (call.Name.StartsWith("field_", StringComparison.Ordinal)
                || call.Name.StartsWith("rule_", StringComparison.Ordinal))) return;
            var span = node.Span;
            if (span.Length > 0 && span.EndOffset <= expression.Source.Length)
                lines.Add($"{expression.Source.Substring(span.Offset, span.Length).Trim()} = {result}");
        }
        return _evaluator.Evaluate(expression, env with { Evaluated = Record });
    }

    private bool Matches(ParsedExpression? when, ExpressionEnvironment env) =>
        when == null || _evaluator.EvaluateBoolean(when, env);

    public void Run(string id, params ExpressionValue[] args) => Atomic(() => Execute(id, args));

    private void Execute(string id, IReadOnlyList<ExpressionValue> args)
    {
        if (!_definitions.Actions.TryGetValue(id, out var action)) throw new InvalidOperationException($"Unknown action '{id}'.");
        Enter(id);
        try
        {
            var env = Bind(id, action.Parameters, args);
            if (!Matches(action.When, env)) return;
            foreach (var step in action.Steps) Operation(id, step, env);
        }
        finally { _depth--; }
    }

    private void Operation(string source, ModOperation op, ExpressionEnvironment env)
    {
        if (++_steps > MaxOperations) throw new InvalidOperationException($"Too many MOD operations at '{source}'.");
        if (!Matches(op.When, env)) return;
        var args = _evaluator.EvaluateArguments(op.Call, env);
        var id = args[0].AsString(source);
        if (op.Call.Root.Name == "run_action") { Execute(id, args.Skip(1).ToArray()); return; }
        var target = args[1].AsString(source);
        switch (op.Call.Root.Name)
        {
            case "field_set": Stage(id, target, args[2], source); break;
            case "field_reset": Stage(id, target, null, source); break;
            case "field_add":
                Stage(id, target, ExpressionValue.FromNumber(Read(id, target).AsNumber(id) + args[2].AsNumber(id)), source);
                break;
            case "emit_signal": Dispatch(id, target, args[2].AsNumber(id), ""); break;
            default: throw new InvalidOperationException($"Unsupported operation {op.Call.Source}.");
        }
    }

    public void Emit(string signal, string subject, double value)
    {
        if (!signal.Contains('.')) throw new InvalidOperationException("Custom signals require a MOD prefix.");
        Atomic(() => Dispatch(signal, subject, value, ""));
    }

    internal void Notify(string name, string subject, double amount, string result)
    {
        if (!_definitions.Subscriptions.Any(x => x.Event == name)) return;
        try { Atomic(() => Dispatch(name, subject, amount, result)); }
        catch (Exception ex) when (ex is InvalidOperationException or ExpressionException or ArgumentException)
        {
            _session.DiagnosticLogger.Warning($"MOD event '{name}' for '{subject}' rolled back: {ex.Message}");
        }
    }

    private void Dispatch(string name, string subject, double amount, string result)
    {
        Enter(name);
        try
        {
            var env = Scope(new Dictionary<string, ExpressionValue>
            {
                ["event_id"] = ExpressionValue.FromString(subject),
                ["event_value"] = ExpressionValue.FromNumber(amount),
                ["event_result"] = ExpressionValue.FromString(result)
            });
            foreach (var sub in _definitions.Subscriptions)
                if (sub.Event == name) Operation(sub.Id, sub.Handler, env);
        }
        finally { _depth--; }
    }
}
