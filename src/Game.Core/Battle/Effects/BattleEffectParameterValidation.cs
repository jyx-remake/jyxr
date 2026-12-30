using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace Game.Core.Battle;

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class NotWhiteSpaceAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) =>
        value is string text && !string.IsNullOrWhiteSpace(text);
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class ProbabilityAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) =>
        value is double number && double.IsFinite(number) && number is >= 0d and <= 1d;
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class NonNegativeAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value switch
    {
        int number => number >= 0,
        double number => double.IsFinite(number) && number >= 0d,
        _ => false,
    };
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class PositiveAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value switch
    {
        int number => number > 0,
        double number => double.IsFinite(number) && number > 0d,
        _ => false,
    };
}

internal static class BattleEffectParameterValidation
{
    public static void Validate<TParameters>(string effectId, TParameters parameters)
    {
        var results = new List<ValidationResult>();
        var context = new ValidationContext(parameters!);
        if (context.ObjectType.IsCollectible)
            ValidatePluginParameters(context, results);
        else
            Validator.TryValidateObject(context.ObjectInstance, context, results, validateAllProperties: true);
        if (results.Count == 0)
        {
            return;
        }

        var errors = string.Join("; ", results.Select(FormatResult));
        throw new InvalidOperationException(
            $"Custom battle effect '{effectId}' parameters failed validation: {errors}");
    }

    // Validator's descriptor cache can outlive the collectible assembly. Read annotations
    // directly and supply display names so validation doesn't populate that cache.
    private static void ValidatePluginParameters(ValidationContext context, List<ValidationResult> results)
    {
        context.DisplayName = context.ObjectType.Name;
        foreach (var property in context.ObjectType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetMethod == null || property.GetIndexParameters().Length != 0) continue;
            var member = new ValidationContext(context.ObjectInstance)
            {
                MemberName = property.Name, DisplayName = property.Name
            };
            foreach (var attribute in property.GetCustomAttributes<ValidationAttribute>())
                if (attribute.GetValidationResult(property.GetValue(context.ObjectInstance), member) is { } error)
                    results.Add(error);
        }
        if (results.Count != 0) return;
        foreach (var attribute in context.ObjectType.GetCustomAttributes<ValidationAttribute>())
            if (attribute.GetValidationResult(context.ObjectInstance, context) is { } error)
                results.Add(error);
        if (results.Count == 0 && context.ObjectInstance is IValidatableObject validatable)
            results.AddRange(validatable.Validate(context).OfType<ValidationResult>());
    }

    private static string FormatResult(ValidationResult result)
    {
        var members = string.Join(", ", result.MemberNames);
        return string.IsNullOrEmpty(members)
            ? result.ErrorMessage ?? "unknown validation error"
            : $"{members}: {result.ErrorMessage}";
    }
}
