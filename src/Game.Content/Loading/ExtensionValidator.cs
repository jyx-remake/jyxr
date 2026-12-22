using Game.Core.Definitions;
using Game.Core.Story;
using Game.Expressions;
using System.Diagnostics.CodeAnalysis;
using static Game.Content.Loading.JsonContentLoader;

namespace Game.Content.Loading;

internal sealed class ExtensionValidator(InMemoryContentRepository repo, ExtensionSources? sources)
{
    private readonly ModExtensions _defs = repo.Extensions;
    private readonly Dictionary<string, HashSet<string>> _edges = [];
    private readonly Dictionary<string, string> _signals = [];
    private string _kind = "", _id = "";

    public void Validate()
    {
        foreach (var collection in _defs.Collections.Values)
        {
            Begin("collection", collection.Id);
            Require(collection.Entries.All(x => !string.IsNullOrWhiteSpace(x.Id) && !string.IsNullOrWhiteSpace(x.Name))
                && collection.Entries.DistinctBy(x => x.Id).Count() == collection.Entries.Count, "Invalid or duplicate entries");
        }
        foreach (var field in _defs.Fields.Values)
        {
            Begin("field", field.Id);
            Target(field.Target);
            Require(Enum.IsDefined(field.Type) && Enum.IsDefined(field.Access) && Enum.IsDefined(field.Overflow), "Invalid field enum");
            Require(!(field.Min > field.Max) && (field.Type == FieldType.Number ||
                field.Min == null && field.Max == null && field.Overflow == FieldOverflow.Reject), "Invalid range");
            Require(field.Choices == null || field.Type == FieldType.Text && field.Choices.Count > 0 &&
                field.Choices.Distinct().Count() == field.Choices.Count, "Invalid choices");
            try { field.Normalize(field.Initial, false); }
            catch (Exception ex) { throw new ContentLoadException($"{Location}: invalid default. {ex.Message}", ex); }
        }
        foreach (var rule in _defs.Rules.Values)
        {
            Begin("rule", rule.Id);
            Require(Enum.IsDefined(rule.Type), "Invalid return type");
            Parameters(rule.Parameters);
            Check(rule.Value);
        }
        foreach (var action in _defs.Actions.Values)
        {
            Begin("modAction", action.Id);
            Parameters(action.Parameters);
            Check(action.When);
            Require(action.Steps.Count > 0, "Empty action");
            foreach (var step in action.Steps) Operation(step);
        }
        foreach (var view in _defs.Views)
        {
            Begin("view", view.Id);
            Target(view.Source);
            Require(view.Slot == "hero.adventure" && view.Template is "single" or "list" &&
                (view.Template == "list" || view.Source == "run") && view.Limit is not <= 0 &&
                view.Columns.Count > 0 && !string.IsNullOrWhiteSpace(view.Title), "Invalid view");
            Check(view.VisibleWhen);
            Check(view.SortBy);
            foreach (var column in view.Columns) Check(column.Value);
            if (view.Button is { } button)
            {
                Require(button.Call.Root.Name == "run_action" && !string.IsNullOrWhiteSpace(button.Label), "Expected action button");
                Check(button.EnabledWhen);
                Check(button.Call);
            }
        }
        foreach (var map in repo.Maps.Values)
        {
            Begin("map", map.Id);
            foreach (var entry in map.Locations.SelectMany(x => x.Events)) { Check(entry.When); Check(entry.Action); }
        }
        foreach (var trigger in repo.WorldTriggers)
        {
            Begin("worldTrigger", trigger.Id);
            Check(trigger.When);
            Check(trigger.Action);
        }
        foreach (var quest in repo.Quests.Values)
        {
            Begin("quest", quest.Id);
            foreach (var stage in quest.Stages)
            {
                Check(stage.When);
                foreach (var goal in stage.Objectives) { Check(goal.Done); Check(goal.Count); }
            }
        }
        foreach (var segment in repo.StorySegments.Values)
        {
            Begin("story", segment.ScriptId);
            Steps(segment.Segment.Steps);
        }
        foreach (var sub in _defs.Subscriptions)
        {
            Begin("subscription", sub.Id);
            Operation(sub.Handler);
        }
        foreach (var sub in _defs.Subscriptions)
        {
            Begin("subscription", sub.Id);
            if (sub.Event is "item_acquired" or "party_joined" or "battle_ended") continue;
            Require(_signals.TryGetValue(sub.Event, out var owner), $"Unknown signal '{sub.Event}'");
            Require(sources == null || sources.CanUse(Origin("").Mod, owner!), $"Missing dependency '{owner}'");
            Edge("signal:" + sub.Event, "subscription:" + sub.Id);
        }
        var done = new HashSet<string>();
        var stack = new HashSet<string>();
        void Visit(string key)
        {
            if (done.Contains(key)) return;
            Ensure(stack.Count < 64 && stack.Add(key), $"Recursive or too deep MOD call: {string.Join(" -> ", stack)} -> {key}");
            if (_edges.TryGetValue(key, out var children)) foreach (var child in children) Visit(child);
            stack.Remove(key);
            done.Add(key);
        }
        foreach (var parent in _edges.Keys) Visit(parent);
    }

    private void Begin(string kind, string id) => (_kind, _id) = (kind, id);
    private ExtensionSources.Source Origin(string text) => sources == null ? new("", _id) :
        _kind == "story" ? new(_id.Split('/')[0], _id) : sources.Expression(_kind, _id, text);
    private string Location => $"{Origin("").Path} [{_kind}:{_id}]";
    private void Require([DoesNotReturnIf(false)] bool valid, string error) { if (!valid) throw new ContentLoadException($"{Location}: {error}"); }

    private void Target(string target)
    {
        if (target is "run" or "character" or "sect") return;
        Require(_defs.Collections.ContainsKey(target), $"Unknown target '{target}'");
        Access("collection", target, "", false);
    }

    private void Parameters(IReadOnlyList<ModParameter> parameters)
    {
        Require(parameters.DistinctBy(x => x.Name).Count() == parameters.Count, "Duplicate parameter");
        foreach (var parameter in parameters)
        {
            ExpressionSymbol.Validate(parameter.Name);
            Require(Enum.IsDefined(parameter.Type) && parameter.Name is not ("true" or "false" or "in" or "and" or "or" or "not"),
                $"Invalid parameter {parameter.Name}");
        }
    }

    private void Edge(string parent, string child)
    {
        if (!_edges.TryGetValue(parent, out var set)) _edges.Add(parent, set = []);
        set.Add(child);
    }

    private void Access(string kind, string id, string text, bool ownerOnly)
    {
        if (sources == null) return;
        var caller = Origin(text);
        var owner = sources.Get(kind, id).Mod;
        Require(caller.Mod == owner || !ownerOnly && sources.CanUse(caller.Mod, owner),
            $"{caller.Path}: '{caller.Mod}' cannot access {kind} '{id}' owned by '{owner}'");
    }

    private void Check(ParsedExpression? expression)
    {
        if (expression != null) Walk(expression.Root, expression.Source, false);
    }
    private void Check(ParsedCall call) => Walk(call.Root, call.Source, true);

    private void Operation(ModOperation op)
    {
        Require(op.Call.Root.Name is "field_set" or "field_add" or "field_reset" or "run_action" or "emit_signal",
            $"Unsupported operation {op.Call.Source}");
        Check(op.When);
        Check(op.Call);
    }

    private void Walk(ExpressionSyntax node, string source, bool command)
    {
        if (node is CallExpressionSyntax call)
        {
            if (_kind is "rule" or "modAction" or "view" or "subscription")
                Require(call.Name != "chance" && (_kind != "rule" || call.Name != "quest_is"), $"Disallowed {call.Name}");
            var name = call.Name;
            if (name.StartsWith("field_", StringComparison.Ordinal) || name.StartsWith("rule_", StringComparison.Ordinal)
                || name is "run_action" or "emit_signal")
            {
                if (call.Arguments.FirstOrDefault() is not LiteralExpressionSyntax { Value.Text: { } id })
                    throw new ContentLoadException($"{Location}: {name} requires a literal ID.");
                var args = call.Arguments;
                var writes = name is "field_set" or "field_add" or "field_reset" or "run_action" or "emit_signal";
                Require(command == writes, $"Invalid context for {name}");
                if (name.StartsWith("field_", StringComparison.Ordinal))
                {
                    Require(_defs.Fields.TryGetValue(id, out var f), $"Unknown field '{id}'");
                    Access("field", id, source, writes || f.Access != FieldAccess.PublicRead);
                    Require(args.Count == (name is "field_add" or "field_set" ? 3 : 2) &&
                        (writes ? name != "field_add" || f.Type == FieldType.Number : name == "field_" + f.Type.ToString().ToLowerInvariant()),
                        $"Invalid signature {source}");
                    if (args[1] is LiteralExpressionSyntax literal)
                        Require(literal.Value.Text is { } targetId && f.Accepts(repo, targetId), $"Unknown {f.Target} target {source}");
                    if (args.Count == 3 && args[2] is LiteralExpressionSyntax value)
                        Require(value.Value.Kind == f.Type.Kind(), $"Expected {f.Type} for {id}");
                }
                else if (name == "emit_signal")
                {
                    var owner = Origin(source).Mod;
                    Require(args.Count == 3 && id.Contains('.') && !id.EndsWith('.') &&
                        (sources == null || id.StartsWith(owner + ".", StringComparison.Ordinal)), $"Invalid signal '{id}'");
                    Require(!_signals.TryGetValue(id, out var existing) || existing == owner, $"Signal '{id}' owned by '{existing}'");
                    _signals[id] = owner;
                    Edge(_kind + ":" + _id, "signal:" + id);
                }
                else
                {
                    var kind = name == "run_action" ? "modAction" : "rule";
                    IReadOnlyList<ModParameter> parameters;
                    if (kind == "rule")
                    {
                        Require(_defs.Rules.TryGetValue(id, out var r) && name == "rule_" + r.Type.ToString().ToLowerInvariant(),
                            $"Unknown rule or wrong return type '{id}'");
                        parameters = r!.Parameters;
                    }
                    else
                    {
                        Require(_defs.Actions.TryGetValue(id, out var a), $"Unknown action '{id}'");
                        parameters = a!.Parameters;
                    }
                    Access(kind, id, source, false);
                    Edge(_kind + ":" + _id, kind + ":" + id);
                    Require(args.Count == parameters.Count + 1, $"Invalid argument count {source}");
                    for (int i = 0; i < parameters.Count; i++)
                        if (args[i + 1] is LiteralExpressionSyntax arg)
                            Require(arg.Value.Kind == parameters[i].Type.Kind(), $"Invalid argument {parameters[i].Name} in {source}");
                }
            }
        }
        foreach (var child in node.Children()) Walk(child, source, false);
    }

    private void Steps(IReadOnlyList<Step> steps)
    {
        void Options(IReadOnlyList<ChoiceOption> options)
        {
            foreach (var o in options) { Check(o.When); Steps(o.Steps); }
        }
        foreach (var step in steps)
            switch (step)
            {
                case CommandStep c: Check(c.Call); break;
                case SetVariableStep v: Check(v.Value); break;
                case BranchStep b:
                    foreach (var branch in b.Cases) { Check(branch.When); Steps(branch.Steps); }
                    Steps(b.Fallback ?? []);
                    break;
                case BattleStep b:
                    foreach (var outcome in b.Outcomes.Values) Steps(outcome);
                    break;
                case ChoiceStep choice:
                    foreach (var block in choice.Blocks)
                        if (block is ChoiceOptionsBlock o) Options(o.Options);
                        else if (block is ChoiceBranchBlock group)
                        {
                            foreach (var branch in group.Cases) { Check(branch.When); Options(branch.Options); }
                            Options(group.Fallback ?? []);
                        }
                    break;
            }
    }
}
