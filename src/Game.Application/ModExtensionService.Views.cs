using Game.Core.Definitions;

namespace Game.Application;

public sealed record ModViewRow(string Id, IReadOnlyList<string> Cells, bool Enabled, double Score);
public sealed record ModView(string Id, string Title, IReadOnlyList<string> Headers,
    IReadOnlyList<ModViewRow> Rows, string? Button);

public sealed partial class ModExtensionService
{
    private IEnumerable<ModCollectionEntry> Targets(string source)
    {
        var content = _session.ContentRepository;
        return source switch
        {
            "run" => [new("run", "")],
            "sect" => content.Sects.Values.Select(x => new ModCollectionEntry(x.Id, x.Name)),
            "character" => content.GetCharacters().Select(x => new ModCollectionEntry(x.Id,
                _session.State.Party.TryGetCharacter(x.Id, out var c) ? c.Name : x.Name)),
            _ => _definitions.Collections[source].Entries
        };
    }

    private ExpressionEnvironment RowScope(ModCollectionEntry row) => Scope(new Dictionary<string, ExpressionValue>
    {
        ["row_id"] = ExpressionValue.FromString(row.Id),
        ["row_name"] = ExpressionValue.FromString(row.Name)
    });

    private ModView Project(ModViewDefinition view)
    {
        var rows = new List<ModViewRow>();
        foreach (var row in Targets(view.Source))
        {
            var env = RowScope(row);
            if (!Matches(view.VisibleWhen, env)) continue;
            var cells = view.Columns.Select(c => _evaluator.Evaluate(c.Value, env).ToString()).ToArray();
            rows.Add(new(row.Id, cells, Matches(view.Button?.EnabledWhen, env),
                view.SortBy == null ? 0 : _evaluator.Evaluate(view.SortBy, env).AsNumber(view.Id)));
        }
        var ordered = view.Descending ? rows.OrderByDescending(x => x.Score) : rows.OrderBy(x => x.Score);
        return new(view.Id, view.Title, view.Columns.Select(c => c.Label).ToArray(),
            ordered.ThenBy(x => x.Id, StringComparer.Ordinal).Take(view.Limit ?? int.MaxValue).ToArray(),
            view.Button?.Label);
    }

    public IReadOnlyList<ModView> Views()
    {
        var result = new List<ModView>();
        foreach (var view in _definitions.Views)
        {
            try
            {
                var current = Project(view);
                if (!view.HideWhenEmpty || current.Rows.Count > 0) result.Add(current);
            }
            catch (Exception ex) when (ex is ExpressionException or InvalidOperationException or ArgumentException)
            {
                _session.DiagnosticLogger.Warning($"View '{view.Id}' failed: {ex.Message}");
            }
        }
        return result;
    }

    public bool Press(string viewId, string rowId)
    {
        if (!_session.Execution.CanSave) return false;
        var view = _definitions.Views.FirstOrDefault(x => x.Id == viewId);
        if (view?.Button == null || !Project(view).Rows.Any(r => r.Id == rowId && r.Enabled)) return false;
        var target = Targets(view.Source).Single(x => x.Id == rowId);
        var args = _evaluator.EvaluateArguments(view.Button.Call, RowScope(target));
        Run(args[0].AsString(viewId), args.Skip(1).ToArray());
        return true;
    }

    private void ValidateExpressions()
    {
        var functions = _scope.Functions;
        var analyzer = new ExpressionAnalyzer();
        const ExpressionValueKind boolean = ExpressionValueKind.Boolean;
        const ExpressionValueKind number = ExpressionValueKind.Number;

        var locals = new Dictionary<string, ExpressionValueKind>();
        // Story variables can be created later. Only bind types that the current definition declares.
        void CheckTypes(string owner, ExpressionSyntax syntax, string source)
        {
            foreach (var call in syntax.Calls())
            {
                if (call.Arguments.FirstOrDefault() is not LiteralExpressionSyntax { Value.Text: { } id }) continue;
                if (call.Name is "field_set" or "field_add")
                    Expect(call.Arguments[2], _definitions.Fields[id].Type.Kind());
                IReadOnlyList<ModParameter>? parameters = call.Name switch
                {
                    "run_action" => _definitions.Actions[id].Parameters,
                    "rule_text" or "rule_bool" or "rule_number" => _definitions.Rules[id].Parameters,
                    _ => null
                };
                if (parameters == null) continue;
                for (var i = 0; i < parameters.Count; i++) Expect(call.Arguments[i + 1], parameters[i].Type.Kind());
            }

            void Expect(ExpressionSyntax argument, ExpressionValueKind expected)
            {
                if (argument is IdentifierExpressionSyntax variable && locals.TryGetValue(variable.Name, out var kind) && kind != expected)
                    throw new InvalidOperationException($"{owner} ({source}): '{variable.Name}' requires {expected}, got {kind}.");
                var error = analyzer.Analyze(argument, functions, expectedKind: expected)
                    .FirstOrDefault(d => d.Severity == ExpressionDiagnosticSeverity.Error);
                if (error != null) throw new InvalidOperationException($"{owner} ({source}): {error.Message}");
            }
        }
        void Check(string owner, ParsedExpression? expression, ExpressionValueKind? expected = null)
        {
            if (expression == null) return;
            CheckTypes(owner, expression.Root, expression.Source);
            var errors = analyzer.Analyze(expression.Root, functions, expectedKind: expected);
            if (errors.FirstOrDefault(d => d.Severity == ExpressionDiagnosticSeverity.Error) is { } error)
                throw new InvalidOperationException($"{owner} ({expression.Source}): {error.Message}");
        }
        void Call(string owner, ParsedCall call)
        {
            CheckTypes(owner, call.Root, call.Source);
            var errors = analyzer.AnalyzeCall(call.Root, _session.StoryService.CommandDispatcher.Registry, functions);
            if (errors.FirstOrDefault(d => d.Severity == ExpressionDiagnosticSeverity.Error) is { } error)
                throw new InvalidOperationException($"{owner} ({call.Source}): {error.Message}");
        }
        void CheckOperation(string owner, ModOperation step)
        {
            Check(owner, step.When, boolean);
            Call(owner, step.Call);
        }
        foreach (var rule in _definitions.Rules.Values)
        {
            locals = rule.Parameters.ToDictionary(p => p.Name, p => p.Type.Kind());
            Check(rule.Id, rule.Value, rule.Type.Kind());
        }
        foreach (var action in _definitions.Actions.Values)
        {
            locals = action.Parameters.ToDictionary(p => p.Name, p => p.Type.Kind());
            Check(action.Id, action.When, boolean);
            foreach (var step in action.Steps) CheckOperation(action.Id, step);
        }
        locals = new() { ["event_id"] = ExpressionValueKind.String, ["event_value"] = number, ["event_result"] = ExpressionValueKind.String };
        foreach (var sub in _definitions.Subscriptions) CheckOperation(sub.Id, sub.Handler);
        locals = new() { ["row_id"] = ExpressionValueKind.String, ["row_name"] = ExpressionValueKind.String };
        foreach (var view in _definitions.Views)
        {
            Check(view.Id, view.VisibleWhen, boolean);
            Check(view.Id, view.SortBy, number);
            foreach (var col in view.Columns) Check(view.Id, col.Value);
            if (view.Button is { } button)
            {
                Check(view.Id, button.EnabledWhen, boolean);
                Call(view.Id, button.Call);
            }
        }
    }
}
