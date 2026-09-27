using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.AspNetCore.Mvc.DataAnnotations;
using Microsoft.Extensions.Localization;

namespace EcommerceApp.Helpers;

// Central display defaults keep database models, limits and validation rules intact.
public sealed class ArabicValidationMetadata : IValidationMetadataProvider
{
    public void CreateValidationMetadata(ValidationMetadataProviderContext context)
    {
        foreach (var attribute in context.ValidationMetadata.ValidatorMetadata.OfType<ValidationAttribute>())
        {
            if (attribute.ErrorMessageResourceType != null || attribute.ErrorMessage?.Any(c => c is >= '\u0600' and <= '\u06ff') == true) continue;
            attribute.ErrorMessage = attribute switch
            {
                RequiredAttribute => "هذا الحقل مطلوب.",
                EmailAddressAttribute => "صيغة البريد الإلكتروني غير صحيحة.",
                PhoneAttribute => "رقم الهاتف غير صحيح.",
                CompareAttribute => "القيمتان غير متطابقتين.",
                RangeAttribute range => $"أدخل قيمة بين {range.Minimum} و{range.Maximum}.",
                MaxLengthAttribute length => $"الحد الأقصى المسموح {length.Length} حرفًا.",
                MinLengthAttribute length => $"الحد الأدنى المطلوب {length.Length} حرفًا.",
                StringLengthAttribute length => $"أدخل نصًا بطول من {length.MinimumLength} إلى {length.MaximumLength} حرفًا.",
                RegularExpressionAttribute => "القيمة لا تطابق الصيغة المطلوبة.",
                _ => "القيمة المدخلة غير صحيحة."
            };
        }
    }
}

// MVC creates implicit required client validators for non-nullable value types
// after metadata providers run. Translate those through the standard adapter seam.
public sealed class ArabicValidationAttributeAdapterProvider : IValidationAttributeAdapterProvider
{
    private readonly ValidationAttributeAdapterProvider _inner = new();
    public IAttributeAdapter? GetAttributeAdapter(ValidationAttribute attribute, IStringLocalizer? stringLocalizer)
    {
        if (attribute is RequiredAttribute && attribute.ErrorMessage == null && attribute.ErrorMessageResourceType == null)
            attribute.ErrorMessage = "هذا الحقل مطلوب.";
        return _inner.GetAttributeAdapter(attribute, stringLocalizer);
    }
}
