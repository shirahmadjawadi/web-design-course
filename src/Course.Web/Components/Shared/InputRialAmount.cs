using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;
using System.Globalization;
using System.Diagnostics.CodeAnalysis;
using UniversityLoanFund.Application.Members;

namespace UniversityLoanFund.Web.Components;

public sealed class InputRialAmount : InputNumber<long>
{
    protected override string? FormatValueAsString(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    protected override bool TryParseValueFromString(string? value, out long result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        var normalized = RialInputText.Unformat(value);
        if (long.TryParse(normalized, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result))
        { validationErrorMessage = null; return true; }
        validationErrorMessage = string.Format(CultureInfo.CurrentCulture, ParsingErrorMessage ?? "The {0} field must be an integer amount.", DisplayName ?? FieldIdentifier.FieldName);
        return false;
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "text");
        builder.AddMultipleAttributes(2, AdditionalAttributes);
        builder.AddAttribute(3, "name", NameAttributeValue);
        builder.AddAttribute(4, "class", CssClass);
        builder.AddAttribute(5, "value", CurrentValueAsString);
        builder.AddAttribute(6, "oninput", EventCallback.Factory.CreateBinder<string?>(this,
            value => CurrentValueAsString = value, CurrentValueAsString));
        builder.SetUpdatesAttributeName("value");
        builder.AddAttribute(7, "inputmode", "numeric");
        builder.AddAttribute(8, "dir", "ltr");
        builder.AddAttribute(9, "data-rial-amount", "true");
        builder.CloseElement();
    }
}

internal static class RialInputText
{
    internal static string Unformat(string? value) => CourseMemberRules.NormalizeDigitsAndLetters(value?.Trim() ?? "").Replace(",", "").Replace("\u066c", "");
    internal static string Format(string? value)
    {
        var raw = Unformat(value);
        if (raw.Length == 0 || raw.Any(c => c is < '0' or > '9')) return value ?? "";
        return System.Text.RegularExpressions.Regex.Replace(raw, @"\B(?=(\d{3})+(?!\d))", ",");
    }
}

public sealed class InputRialText : InputBase<string?>
{
    protected override string? FormatValueAsString(string? value) => RialInputText.Format(value);
    protected override bool TryParseValueFromString(string? value, out string? result, [NotNullWhen(false)] out string? validationErrorMessage)
    { result = RialInputText.Unformat(value); validationErrorMessage = null; return true; }
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddMultipleAttributes(1, AdditionalAttributes);
        builder.AddAttribute(2, "type", "text");
        builder.AddAttribute(3, "name", NameAttributeValue);
        builder.AddAttribute(4, "class", CssClass);
        builder.AddAttribute(5, "value", CurrentValueAsString);
        builder.AddAttribute(6, "oninput", EventCallback.Factory.CreateBinder<string?>(this, value => CurrentValueAsString = value, CurrentValueAsString));
        builder.SetUpdatesAttributeName("value");
        builder.AddAttribute(7, "inputmode", "numeric");
        builder.AddAttribute(8, "dir", "ltr");
        builder.AddAttribute(9, "data-rial-amount", "true");
        builder.CloseElement();
    }
}

public sealed class InputNullableRialAmount : InputNumber<long?>
{
    protected override string? FormatValueAsString(long? value) => value?.ToString("N0", CultureInfo.InvariantCulture);
    protected override bool TryParseValueFromString(string? value, out long? result, [NotNullWhen(false)] out string? validationErrorMessage)
    {
        var normalized = RialInputText.Unformat(value);
        validationErrorMessage = null;
        if (normalized.Length == 0) { result = null; return true; }
        if (long.TryParse(normalized, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var amount))
        { result = amount; return true; }
        result = null;
        validationErrorMessage = string.Format(CultureInfo.CurrentCulture, ParsingErrorMessage ?? "The {0} field must be an integer amount.", DisplayName ?? FieldIdentifier.FieldName);
        return false;
    }
    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "input");
        builder.AddAttribute(1, "type", "text");
        builder.AddMultipleAttributes(2, AdditionalAttributes);
        builder.AddAttribute(3, "name", NameAttributeValue);
        builder.AddAttribute(4, "class", CssClass);
        builder.AddAttribute(5, "value", CurrentValueAsString);
        builder.AddAttribute(6, "oninput", EventCallback.Factory.CreateBinder<string?>(this,
            value => CurrentValueAsString = value, CurrentValueAsString));
        builder.SetUpdatesAttributeName("value");
        builder.AddAttribute(7, "inputmode", "numeric");
        builder.AddAttribute(8, "dir", "ltr");
        builder.AddAttribute(9, "data-rial-amount", "true");
        builder.CloseElement();
    }
}
