using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace HrmsLogin.Services.Localization;

/// <summary>Translates ASP.NET Core's built-in model binding error messages.</summary>
public static class ModelBindingMessages
{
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
