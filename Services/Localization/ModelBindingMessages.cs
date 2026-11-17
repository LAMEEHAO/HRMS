using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace HrmsLogin.Services.Localization;

/// <summary>Translates ASP.NET Core's built-in model binding error messages.</summary>
public static class ModelBindingMessages
{
    private static readonly string[] Templates =
    [
        "The value '{0}' is invalid.", "The field {0} must be a number.", "The value '{0}' is not valid for {1}.",
        "A value for the '{0}' parameter or property was not provided.", "A value is required.",
        "A non-empty request body is required.", "The value '{0}' is not valid.", "The supplied value is invalid.",
        "The field must be a number.", "The supplied value is invalid for {0}.",
    ];

    /// <summary>
    /// True when <paramref name="message"/> is one of the built-in model binding errors above, in any
    /// interface language (or the framework's own English wording, which starts "The value"/"The supplied value").
    /// </summary>
    public static bool IsBindingMessage(string? message)
    {
        if (string.IsNullOrEmpty(message)) return false;
        if (message.StartsWith("The value", StringComparison.Ordinal) || message.StartsWith("The supplied value", StringComparison.Ordinal))
            return true;
        foreach (var language in AppCultures.Supported)
            foreach (var template in Templates)
            {
                var pattern = "^" + System.Text.RegularExpressions.Regex.Replace(
                    System.Text.RegularExpressions.Regex.Escape(Loc.For(language.Code, template)), @"\\\{\d+}", ".*") + "$";
                if (System.Text.RegularExpressions.Regex.IsMatch(message, pattern, System.Text.RegularExpressions.RegexOptions.Singleline))
                    return true;
            }
        return false;
    }

    public static void Apply(DefaultModelBindingMessageProvider provider)
    {
        provider.SetValueIsInvalidAccessor(value => Loc.T("The value '{0}' is invalid.", value));
        provider.SetValueMustBeANumberAccessor(field => Loc.T("The field {0} must be a number.", field));
        provider.SetValueMustNotBeNullAccessor(value => Loc.T("The value '{0}' is invalid.", value));
        provider.SetAttemptedValueIsInvalidAccessor((value, field) => Loc.T("The value '{0}' is not valid for {1}.", value, field));
        provider.SetMissingBindRequiredValueAccessor(field => Loc.T("A value for the '{0}' parameter or property was not provided.", field));
        provider.SetMissingKeyOrValueAccessor(() => Loc.T("A value is required."));
        provider.SetMissingRequestBodyRequiredValueAccessor(() => Loc.T("A non-empty request body is required."));
        provider.SetNonPropertyAttemptedValueIsInvalidAccessor(value => Loc.T("The value '{0}' is not valid.", value));
        provider.SetNonPropertyUnknownValueIsInvalidAccessor(() => Loc.T("The supplied value is invalid."));
        provider.SetNonPropertyValueMustBeANumberAccessor(() => Loc.T("The field must be a number."));
        provider.SetUnknownValueIsInvalidAccessor(field => Loc.T("The supplied value is invalid for {0}.", field));
    }
}
